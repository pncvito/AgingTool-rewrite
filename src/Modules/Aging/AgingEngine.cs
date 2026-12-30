using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Events;
using Serilog;

namespace AgingTool.Modules.Aging;

/// <summary>
/// 老化状态机：预检、循环、暂停、收尾、试运行和安全中止。
/// 状态切换经 <see cref="TryTransition"/>。先更新 <see cref="State"/> 与 <see cref="Current"/>，再发事件。
/// </summary>
public sealed class AgingEngine : IAgingEngine
{
    private static readonly TimeSpan DiPollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan PausePollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan DryRunStepDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan DefaultFailedCycleRetryDelay = TimeSpan.FromSeconds(1);
    private const string AdapterCancelled = "已取消。";

    private readonly IBurnInConfigStore _store;
    private readonly IMotionAdapter _motion;
    private readonly IAxisTravelStore _travel;
    private readonly IAlarmService _alarms;
    private readonly IAuthService _auth;
    private readonly IEventAggregator? _events;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly AgingPrecheck _precheck;
    private readonly IBoardOperationGate? _board;
    private readonly TimeSpan _failedCycleRetryDelay;
    private readonly TimeSpan _moveTimeout;
    private readonly object _gate = new();

    private AgingEngineState _state = AgingEngineState.Idle;
    private AgingRunData _current = new() { State = AgingEngineState.Idle };
    private BurnInConfig? _config;
    private AgingSessionRecord? _session;
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _finishCts;
    private CancellationTokenSource? _homeCts;
    private int _homing;
    private Task? _loop;
    private TaskCompletionSource? _sessionDone;
    private bool _stopRequested;
    private bool _abortRequested;
    private bool _preventStartOnExit;
    private bool _skipFinishMove;
    private string? _abortReason;
    private DateTimeOffset _startedAt;
    private DateTimeOffset? _pauseStartedAt;
    private TimeSpan _pausedTotal;
    private int _consecutiveFailures;
    private int _attemptedCycles;
    private bool _cycleFaultRaised;
    private readonly List<RunEvent> _runEvents = [];
    private readonly List<AccuracyRecord> _accuracy = [];
    private readonly List<SessionFaultLog> _faults = [];

    public AgingEngine(
        IBurnInConfigStore store,
        IBurnInConfigValidator validator,
        IMotionAdapter motion,
        IAxisTravelStore travel,
        IAlarmService alarms,
        IAuthService auth,
        IEventAggregator? events = null,
        TimeProvider? clock = null,
        ILogger? logger = null,
        IBoardOperationGate? board = null,
        TimeSpan? failedCycleRetryDelay = null,
        TimeSpan? moveTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(travel);
        ArgumentNullException.ThrowIfNull(alarms);
        ArgumentNullException.ThrowIfNull(auth);
        _store = store;
        _motion = motion;
        _travel = travel;
        _alarms = alarms;
        _auth = auth;
        _events = events;
        _clock = clock ?? TimeProvider.System;
        _log = logger ?? Serilog.Log.Logger;
        _precheck = new AgingPrecheck(motion, travel, validator);
        _board = board;
        _failedCycleRetryDelay = failedCycleRetryDelay ?? DefaultFailedCycleRetryDelay;
        _moveTimeout = moveTimeout ?? TimeSpan.FromSeconds(AgingLimits.MoveTimeoutSeconds);
    }

    public AgingEngineState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public bool IsHoming => Volatile.Read(ref _homing) != 0;

    public string? ActiveRunId
    {
        get
        {
            lock (_gate)
            {
                return _current.RunId;
            }
        }
    }

    public AgingRunData Current
    {
        get
        {
            lock (_gate)
            {
                RefreshProgressUnlocked();
                return _current.Copy();
            }
        }
    }

    public event Action<AgingEngineState>? StateChanged;

    public event Action<AgingRunData>? ProgressUpdated;

    public event Action<RunEvent>? RunLog;

    public void PreventStartOnExit()
    {
        lock (_gate)
        {
            _preventStartOnExit = true;
        }
    }

    public async Task<OperationResult> StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_preventStartOnExit)
        {
            return OperationResult.Fail("程序正在退出，不能开始老化。");
        }

        if (!TryEnterBoard(BoardOperation.StartingAging, out var boardRejected))
        {
            return OperationResult.Fail(boardRejected);
        }

        if (!TryBeginStart(cancellationToken, out var token, out var rejected))
        {
            ExitBoard(BoardOperation.StartingAging);
            return OperationResult.Fail(rejected);
        }

        try
        {
            var loaded = LoadConfig();
            if (!loaded.Success)
            {
                return await FailStartAsync(loaded.Message).ConfigureAwait(false);
            }

            var config = _config!;
            Log("Information", config.DryRun ? "开始试运行预检。" : "开始老化预检。");
            var precheck = await _precheck.RunAsync(config, config.DryRun, () => _stopRequested, token)
                .ConfigureAwait(false);
            if (_stopRequested || token.IsCancellationRequested)
            {
                return await CancelStartAsync().ConfigureAwait(false);
            }

            if (!precheck.Success)
            {
                if (precheck.Message == AgingReasons.StartCancelled)
                {
                    return await CancelStartAsync().ConfigureAwait(false);
                }

                return await FailStartAsync(precheck.Message).ConfigureAwait(false);
            }

            BeginSession(config);
            if (!TryTransition([AgingEngineState.Prechecking], AgingEngineState.Running, AgingReasons.PrecheckPassed, out _))
            {
                return await CancelStartAsync().ConfigureAwait(false);
            }

            Log("Information", "预检通过，进入运行。");
            _loop = RunLoopAsync(token);
            return OperationResult.Ok();
        }
        catch (OperationCanceledException)
        {
            return await CancelStartAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "老化启动失败。");
            return await FailStartAsync(ex.Message).ConfigureAwait(false);
        }
        finally
        {
            ExitBoard(BoardOperation.StartingAging);
        }
    }

    public Task<OperationResult> PauseAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryTransition([AgingEngineState.Running], AgingEngineState.Paused, AgingReasons.UserPause, out var rejected))
        {
            return Task.FromResult(OperationResult.Fail(rejected));
        }

        lock (_gate)
        {
            _pauseStartedAt = _clock.GetUtcNow();
        }

        Log("Information", "老化已暂停。");
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> ResumeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryTransition([AgingEngineState.Paused], AgingEngineState.Running, AgingReasons.UserResume, out var rejected))
        {
            return Task.FromResult(OperationResult.Fail(rejected));
        }

        lock (_gate)
        {
            if (_pauseStartedAt is { } pausedAt)
            {
                _pausedTotal += _clock.GetUtcNow() - pausedAt;
                _pauseStartedAt = null;
            }
        }

        Log("Information", "老化已继续。");
        PublishProgress();
        return Task.FromResult(OperationResult.Ok());
    }

    public async Task<OperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AgingEngineState state;
        lock (_gate)
        {
            state = _state;
        }

        if (state is AgingEngineState.Idle or AgingEngineState.Stopped or AgingEngineState.Faulted)
        {
            if (_homeCts is not null)
            {
                _homeCts.Cancel();
                return OperationResult.Ok();
            }

            return OperationResult.Fail("当前没有正在进行的老化。");
        }

        CancellationTokenSource? runCts;
        lock (_gate)
        {
            _stopRequested = true;
            runCts = _runCts;
        }

        if (state == AgingEngineState.Prechecking)
        {
            TryTransition([AgingEngineState.Prechecking], AgingEngineState.Stopping, AgingReasons.UserStop, out _);
        }
        else if (state is AgingEngineState.Running or AgingEngineState.Paused)
        {
            TryTransition(
                [AgingEngineState.Running, AgingEngineState.Paused],
                AgingEngineState.Stopping,
                AgingReasons.UserStop,
                out _);
        }

        CancelQuietly(runCts);
        await WaitForSessionAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult.Ok();
    }

    public async Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        AgingEngineState state;
        lock (_gate)
        {
            state = _state;
        }

        if (state is AgingEngineState.Idle or AgingEngineState.Stopped or AgingEngineState.Faulted)
        {
            return OperationResult.Fail("当前没有正在进行的老化。");
        }

        CancellationTokenSource? runCts;
        CancellationTokenSource? finishCts;
        lock (_gate)
        {
            _abortRequested = true;
            _skipFinishMove = true;
            _abortReason = reason;
            _stopRequested = true;
            runCts = _runCts;
            finishCts = _finishCts;
        }

        TryTransition(
            [AgingEngineState.Prechecking, AgingEngineState.Running, AgingEngineState.Paused, AgingEngineState.Stopping],
            AgingEngineState.Stopping,
            reason,
            out _);
        CancelQuietly(runCts);
        CancelQuietly(finishCts);
        // 原版 AbortAsync 只取消会话，进行中的运动减速停止；急停由安全监控在急停/回路路径另行下发。
        await StopMotionAsync().ConfigureAwait(false);
        await WaitForSessionAsync(cancellationToken).ConfigureAwait(false);
        if (State != AgingEngineState.Faulted)
        {
            await FinishFaultedAsync(reason, wrapUp: false).ConfigureAwait(false);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_preventStartOnExit)
        {
            return OperationResult.Fail("程序正在退出，不能回零。");
        }

        AgingEngineState state;
        lock (_gate)
        {
            state = _state;
        }

        if (state is not (AgingEngineState.Idle or AgingEngineState.Stopped or AgingEngineState.Faulted))
        {
            return OperationResult.Fail("老化进行中，不能回零。");
        }

        if (_motion.ConnectionState is MotionConnectionState.Connecting or MotionConnectionState.Resetting)
        {
            return OperationResult.Fail(BoardOperationGate.BusyMessage);
        }

        if (!TryEnterBoard(BoardOperation.Homing, out var boardRejected))
        {
            return OperationResult.Fail(boardRejected);
        }

        Volatile.Write(ref _homing, 1);
        try
        {
            if (!_motion.IsConnected)
            {
                var connected = await _motion.ConnectAsync(cancellationToken).ConfigureAwait(false);
                if (!connected.Success || !_motion.IsConnected)
                {
                    return OperationResult.Fail(string.IsNullOrWhiteSpace(connected.Message)
                        ? "板卡未连接，不能回零。"
                        : connected.Message);
                }
            }

            if (!string.IsNullOrWhiteSpace(_motion.SafetyConfigWarning))
            {
                return OperationResult.Fail(_motion.SafetyConfigWarning);
            }

            var sample = _motion.ReadSafetySample();
            if (sample.ReadFailed)
            {
                return OperationResult.Fail("安全信号读取失败。");
            }

            if (!string.IsNullOrWhiteSpace(sample.BlockingReason))
            {
                return OperationResult.Fail(sample.BlockingReason);
            }

            _homeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _homeCts.Token;
            try
            {
                var batches = _motion.Config.Axes
                    .Where(axis => axis.HomeOrder is >= 1 and <= 4)
                    .GroupBy(axis => axis.HomeOrder)
                    .OrderBy(group => group.Key);
                foreach (var batch in batches)
                {
                    token.ThrowIfCancellationRequested();
                    var blocked = HomeBlocked();
                    if (blocked is not null)
                    {
                        return OperationResult.Fail(blocked);
                    }

                    var names = batch.Select(axis => axis.Name).ToArray();
                    var homes = names.Select(name => HomeOneAsync(name, token)).ToArray();
                    OperationResult[] results = [];
                    try
                    {
                        results = await Task.WhenAll(homes).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        AxisStopUnconfirmedException? unconfirmed = null;
                        foreach (var home in homes)
                        {
                            try
                            {
                                await home.ConfigureAwait(false);
                            }
                            catch (AxisStopUnconfirmedException ex)
                            {
                                unconfirmed ??= ex;
                            }
                            catch (Exception)
                            {
                            }
                        }

                        if (unconfirmed is not null)
                        {
                            throw unconfirmed;
                        }

                        throw;
                    }

                    var failed = results.FirstOrDefault(result => !result.Success);
                    if (failed is not null)
                    {
                        return failed;
                    }
                }

                return OperationResult.Ok();
            }
            catch (OperationCanceledException)
            {
                return OperationResult.Fail("回零已停止。");
            }
            catch (AxisStopUnconfirmedException ex)
            {
                await EmergencyHaltAsync().ConfigureAwait(false);
                return OperationResult.Fail($"轴 {ex.AxisName} 无法确认停稳。");
            }
            finally
            {
                _homeCts.Dispose();
                _homeCts = null;
            }
        }
        finally
        {
            Volatile.Write(ref _homing, 0);
            ExitBoard(BoardOperation.Homing);
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        var config = _config!;
        try
        {
            while (!cancellationToken.IsCancellationRequested && !_stopRequested && !_abortRequested)
            {
                await WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                if (ShouldLeaveLoop())
                {
                    break;
                }

                if (config.RunMode == RunMode.Duration && Elapsed() >= PlannedDuration(config))
                {
                    break;
                }

                if (config.RunMode == RunMode.Cycle && _attemptedCycles >= config.RepeatTimes)
                {
                    break;
                }

                var cycleStarted = _clock.GetUtcNow();
                var cycle = await RunCycleAsync(config, cancellationToken).ConfigureAwait(false);
                if (_abortRequested)
                {
                    await FinishFaultedAsync(_abortReason ?? "安全中止", wrapUp: false).ConfigureAwait(false);
                    return;
                }

                if (_stopRequested || cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (!cycle.Success)
                {
                    if (cycle.Message == AgingReasons.UserStop || ShouldLeaveLoop())
                    {
                        break;
                    }

                    if (!_cycleFaultRaised && !IsCycleCancellation(cycle.Message, cancellationToken))
                    {
                        FailCycle(AlarmCode.AxisAlarm, cycle.Message);
                    }

                    _consecutiveFailures++;
                    Log("Error", cycle.Message);
                    _attemptedCycles++;
                    var limit = config.MaxConsecutiveFailures;
                    if (limit > 0 && _consecutiveFailures >= limit)
                    {
                        await FinishFaultedAsync(cycle.Message, wrapUp: !_skipFinishMove).ConfigureAwait(false);
                        return;
                    }

                    _cycleFaultRaised = false;
                    PublishProgress();
                    await DelayRetryAsync(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    _consecutiveFailures = 0;
                    _cycleFaultRaised = false;
                    var cycleSeconds = (_clock.GetUtcNow() - cycleStarted).TotalSeconds;
                    lock (_gate)
                    {
                        _attemptedCycles++;
                        _current.CompletedCycles++;
                        _current.Stats.CycleCount = _current.CompletedCycles;
                        _current.Stats.LastCycleSeconds = cycleSeconds;
                        _current.Stats.AvgCycleSeconds = AverageCycle(_current.Stats.AvgCycleSeconds, _current.CompletedCycles, cycleSeconds);
                    }

                    PublishProgress();
                }
            }

            if (_abortRequested)
            {
                await FinishFaultedAsync(_abortReason ?? "安全中止", wrapUp: false).ConfigureAwait(false);
                return;
            }

            if (_stopRequested || cancellationToken.IsCancellationRequested)
            {
                await FinishStoppedAsync(userStop: true).ConfigureAwait(false);
                return;
            }

            await FinishCompletedAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (_abortRequested)
            {
                await FinishFaultedAsync(_abortReason ?? "安全中止", wrapUp: false).ConfigureAwait(false);
            }
            else
            {
                await FinishStoppedAsync(userStop: true).ConfigureAwait(false);
            }
        }
        catch (AxisStopUnconfirmedException ex)
        {
            _skipFinishMove = true;
            await EmergencyHaltAsync().ConfigureAwait(false);
            await FinishFaultedAsync($"轴 {ex.AxisName} 无法确认停稳。", wrapUp: false, unconfirmed: true)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "老化循环失败。");
            await FinishFaultedAsync($"调度循环异常中断: {ex.Message}", wrapUp: !_skipFinishMove, unexpected: true)
                .ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (State is not (AgingEngineState.Idle or AgingEngineState.Stopped or AgingEngineState.Faulted))
                {
                    _skipFinishMove = true;
                    await EmergencyHaltAsync().ConfigureAwait(false);
                    await FinishFaultedAsync("老化循环异常结束。", wrapUp: false, unexpected: true).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex, "老化循环收尾失败。");
                TryTransition(
                    [AgingEngineState.Stopping, AgingEngineState.Running, AgingEngineState.Paused, AgingEngineState.Prechecking],
                    AgingEngineState.Faulted,
                    "老化循环异常结束。",
                    out _);
            }

            _sessionDone?.TrySetResult();
        }
    }

    private async Task<OperationResult> RunCycleAsync(BurnInConfig config, CancellationToken cancellationToken)
    {
        var plan = BuildPlan(config);
        if (plan.Count == 0)
        {
            return FailCycle(AlarmCode.PrecheckFailed, "没有可执行的步骤。");
        }

        foreach (var task in plan)
        {
            await WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            if (ShouldLeaveLoop())
            {
                return OperationResult.Fail(AgingReasons.UserStop);
            }

            var step = await RunStepAsync(config, task, cancellationToken).ConfigureAwait(false);
            if (!step.Success)
            {
                return step;
            }

            if (config.DryRun)
            {
                await Task.Delay(DryRunStepDelay, cancellationToken).ConfigureAwait(false);
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> RunStepAsync(
        BurnInConfig config,
        BurnInTask task,
        CancellationToken cancellationToken)
    {
        Log("Information", $"开始步骤「{task.TaskName}」。");
        if (!config.DryRun)
        {
            foreach (var axis in AgingPrecheck.EnabledAxes(task.SafeAxes))
            {
                var moved = await MoveAxisAsync(axis, axis.SafePos, cancellationToken).ConfigureAwait(false);
                if (!moved.Success)
                {
                    return FailIfCycleFault(moved, AlarmCode.AxisAlarm, cancellationToken);
                }
            }
        }

        using var stepCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var jobs = new List<Task<OperationResult>>();

        foreach (var axis in AgingPrecheck.EnabledAxes(task.Axes))
        {
            jobs.Add(RunAxisAsync(config, axis, stepCts));
        }

        var cylinders = AgingPrecheck.EnabledCylinders(task.Cylinders).ToList();
        if (cylinders.Count > 0)
        {
            jobs.Add(RunCylindersAsync(config, cylinders, stepCts.Token));
        }

        foreach (var signal in AgingPrecheck.EnabledDo(task.DoSignals))
        {
            jobs.Add(RunDoAsync(config, signal, stepCts.Token));
        }

        if (!config.DryRun)
        {
            foreach (var signal in AgingPrecheck.EnabledDi(task.DiSignals))
            {
                jobs.Add(RunDiAsync(config, signal, stepCts.Token));
            }
        }

        if (jobs.Count == 0)
        {
            return OperationResult.Ok();
        }

        var pending = jobs.ToList();
        while (pending.Count > 0)
        {
            var finished = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(finished);
            OperationResult result;
            try
            {
                result = await finished.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                stepCts.Cancel();
                var drained = await DrainStepJobsAsync(pending).ConfigureAwait(false);
                if (drained is not null)
                {
                    throw drained;
                }

                if (ex is AxisStopUnconfirmedException)
                {
                    throw;
                }

                throw;
            }

            if (!result.Success)
            {
                stepCts.Cancel();
                var drained = await DrainStepJobsAsync(pending).ConfigureAwait(false);
                if (drained is not null)
                {
                    throw drained;
                }

                if (!config.DryRun)
                {
                    await StopMotionAsync().ConfigureAwait(false);
                }

                return result;
            }
        }

        return OperationResult.Ok();
    }

    private static async Task<AxisStopUnconfirmedException?> DrainStepJobsAsync(List<Task<OperationResult>> pending)
    {
        AxisStopUnconfirmedException? unconfirmed = null;
        foreach (var job in pending)
        {
            try
            {
                await job.ConfigureAwait(false);
            }
            catch (AxisStopUnconfirmedException ex)
            {
                unconfirmed ??= ex;
            }
            catch (Exception)
            {
            }
        }

        return unconfirmed;
    }

    private async Task<OperationResult> RunAxisAsync(
        BurnInConfig config,
        BurnInAxis axis,
        CancellationTokenSource stepCts)
    {
        if (config.DryRun)
        {
            lock (_gate)
            {
                _current.Stats.AxisCycles++;
            }

            return OperationResult.Ok();
        }

        var toEnd = await MoveAxisAsync(axis, axis.EndPos, stepCts.Token).ConfigureAwait(false);
        if (!toEnd.Success)
        {
            return FailIfCycleFault(toEnd, AlarmCode.AxisAlarm, stepCts.Token);
        }

        SampleAxisIfDue(config, axis, "End", axis.EndPos);

        if (_abortRequested || _stopRequested || stepCts.IsCancellationRequested)
        {
            return OperationResult.Fail(_abortReason ?? AgingReasons.UserStop);
        }

        var toStart = await MoveAxisAsync(axis, axis.StartPos, stepCts.Token).ConfigureAwait(false);
        if (!toStart.Success)
        {
            return FailIfCycleFault(toStart, AlarmCode.AxisAlarm, stepCts.Token);
        }

        SampleAxisIfDue(config, axis, "Start", axis.StartPos);

        lock (_gate)
        {
            _current.Stats.AxisCycles++;
        }

        return OperationResult.Ok();
    }

    /// <summary>
    /// 按原版 BuildPlan：顶层 MutexGroups 与轴级 MutexGroup 都视为互斥轴，拆成继承安全轴的独立顺序步骤。
    /// </summary>
    private static IReadOnlyList<BurnInTask> BuildPlan(BurnInConfig config)
    {
        var mutexKeys = (config.MutexGroups ?? [])
            .Where(group => group is not null)
            .SelectMany(group => group.Axes ?? [])
            .Where(axis => axis is not null)
            .Select(AxisKey)
            .Concat((config.Tasks ?? [])
                .Where(task => task is { Enabled: true })
                .SelectMany(task => task.Axes ?? [])
                .Where(axis => axis is { Enabled: true } && !string.IsNullOrWhiteSpace(axis.MutexGroup))
                .Select(AxisKey))
            .ToHashSet(StringComparer.Ordinal);

        var tasks = new List<BurnInTask>();
        foreach (var task in AgingPrecheck.EnabledTasks(config))
        {
            var remaining = (task.Axes ?? []).Where(axis => axis is not null && !mutexKeys.Contains(AxisKey(axis))).ToList();
            var mutex = (task.Axes ?? []).Where(axis => axis is { Enabled: true } && mutexKeys.Contains(AxisKey(axis))).ToList();
            var hasOwnWork = remaining.Any(axis => axis.Enabled)
                || (task.Cylinders ?? []).Any(item => item.Enabled)
                || (task.DiSignals ?? []).Any(item => item.Enabled)
                || (task.DoSignals ?? []).Any(item => item.Enabled);
            if (hasOwnWork || (mutex.Count == 0 && (task.SafeAxes ?? []).Any(axis => axis.Enabled)))
            {
                tasks.Add(CloneTask(task, remaining));
            }

            foreach (var axis in mutex)
            {
                tasks.Add(new BurnInTask
                {
                    TaskName = $"{task.TaskName}-{axis.AxisName}-互斥",
                    Enabled = true,
                    Axes = [axis],
                    SafeAxes = [.. task.SafeAxes ?? []],
                });
            }
        }

        return tasks;
    }

    private static BurnInTask CloneTask(BurnInTask task, List<BurnInAxis> axes) => new()
    {
        TaskName = task.TaskName,
        Enabled = task.Enabled,
        Axes = axes,
        Cylinders = [.. task.Cylinders ?? []],
        DiSignals = [.. task.DiSignals ?? []],
        DoSignals = [.. task.DoSignals ?? []],
        SafeAxes = [.. task.SafeAxes ?? []],
        ExtensionData = task.ExtensionData,
    };

    private static string AxisKey(BurnInAxis axis) => $"{axis.AxisGroup}:{axis.AxisIndex}";

    private async Task<OperationResult> RunCylindersAsync(
        BurnInConfig config,
        IReadOnlyList<BurnInCylinder> cylinders,
        CancellationToken cancellationToken)
    {
        if (config.DryRun)
        {
            lock (_gate)
            {
                _current.Stats.CylinderActions += cylinders.Count;
            }

            return OperationResult.Ok();
        }

        foreach (var cylinder in cylinders)
        {
            var interval = cylinder.DelayMs;
            try
            {
                var extended = await _motion.CylinderExtendAsync(cylinder.CylinderName, waitForSensor: true, cancellationToken)
                    .ConfigureAwait(false);
                if (!extended.Success)
                {
                    return FailIfCycleFault(
                        OperationResult.Fail(string.IsNullOrWhiteSpace(extended.Message)
                            ? $"气缸 {cylinder.CylinderName} 伸出失败。"
                            : extended.Message),
                        AlarmCode.CylinderFault,
                        cancellationToken);
                }

                await DelayMsAsync(interval, cancellationToken).ConfigureAwait(false);
                var retracted = await _motion.CylinderRetractAsync(cylinder.CylinderName, waitForSensor: true, cancellationToken)
                    .ConfigureAwait(false);
                if (!retracted.Success)
                {
                    return FailIfCycleFault(
                        OperationResult.Fail(string.IsNullOrWhiteSpace(retracted.Message)
                            ? $"气缸 {cylinder.CylinderName} 缩回失败。"
                            : retracted.Message),
                        AlarmCode.CylinderFault,
                        cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return OperationResult.Fail(_abortReason ?? AgingReasons.UserStop);
            }

            lock (_gate)
            {
                _current.Stats.CylinderActions++;
            }

            try
            {
                await DelayMsAsync(interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return OperationResult.Fail(_abortReason ?? AgingReasons.UserStop);
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> RunDoAsync(
        BurnInConfig config,
        BurnInDoSignal signal,
        CancellationToken cancellationToken)
    {
        if (config.DryRun)
        {
            lock (_gate)
            {
                _current.Stats.DoToggles += 2;
            }

            return OperationResult.Ok();
        }

        try
        {
            var on = await _motion.WriteDoAsync(signal.DoName, true, cancellationToken).ConfigureAwait(false);
            if (!on.Success)
            {
                return FailIfCycleFault(
                    OperationResult.Fail(string.IsNullOrWhiteSpace(on.Message)
                        ? $"DO {signal.DoName} 打开失败。"
                        : on.Message),
                    AlarmCode.IoFault,
                    cancellationToken);
            }

            lock (_gate)
            {
                _current.Stats.DoToggles++;
            }

            await DelayMsAsync(signal.DelayMs, cancellationToken).ConfigureAwait(false);
            var off = await _motion.WriteDoAsync(signal.DoName, false, cancellationToken).ConfigureAwait(false);
            if (!off.Success)
            {
                return FailIfCycleFault(
                    OperationResult.Fail(string.IsNullOrWhiteSpace(off.Message)
                        ? $"DO {signal.DoName} 关闭失败。"
                        : off.Message),
                    AlarmCode.IoFault,
                    cancellationToken);
            }

            lock (_gate)
            {
                _current.Stats.DoToggles++;
            }

            await DelayMsAsync(signal.DelayMs, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OperationResult.Fail(_abortReason ?? AgingReasons.UserStop);
        }
        finally
        {
            try
            {
                await _motion.WriteDoAsync(signal.DoName, false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 收尾会再关断一次
            }
        }
    }

    private async Task<OperationResult> RunDiAsync(
        BurnInConfig config,
        BurnInDiSignal signal,
        CancellationToken cancellationToken)
    {
        var seconds = signal.SampleSeconds <= 0 ? BurnInDefaults.SampleSeconds : signal.SampleSeconds;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
        bool? last = null;
        var toggles = 0;
        bool? latest = null;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            latest = _motion.ReadDi(signal.DiName);
            if (latest is null)
            {
                var readFail = FailDi(config, signal, $"DI {signal.DiName} 读取失败。");
                return readFail.Success ? readFail : FailIfCycleFault(readFail, AlarmCode.IoFault, cancellationToken);
            }

            if (last is not null && last != latest)
            {
                toggles++;
            }

            last = latest;
            await Task.Delay(DiPollInterval, cancellationToken).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _current.Stats.DiEvents++;
        }

        if (signal.MinToggleCount > 0 && toggles < signal.MinToggleCount)
        {
            var toggleFail = FailDi(config, signal, $"DI {signal.DiName} 翻转次数 {toggles} 少于 {signal.MinToggleCount}。");
            return toggleFail.Success ? toggleFail : FailIfCycleFault(toggleFail, AlarmCode.IoFault, cancellationToken);
        }

        if (signal.ExpectedLevel is 0 or 1)
        {
            var expected = signal.ExpectedLevel == 1;
            if (latest != expected)
            {
                var levelFail = FailDi(config, signal, $"DI {signal.DiName} 电平不符合期望。");
                return levelFail.Success ? levelFail : FailIfCycleFault(levelFail, AlarmCode.IoFault, cancellationToken);
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult FailDi(BurnInConfig config, BurnInDiSignal signal, string message)
    {
        lock (_gate)
        {
            _current.Stats.DiAssertFails++;
        }

        if (!config.StopOnDiAssertFail)
        {
            Log("Warning", message);
            return OperationResult.Ok();
        }

        return OperationResult.Fail(message);
    }

    private async Task<OperationResult> MoveAxisAsync(
        BurnInAxis axis,
        double position,
        CancellationToken cancellationToken)
    {
        var name = AgingPrecheck.ResolvedName(_motion.Config, axis);
        if (name is null)
        {
            return OperationResult.Fail($"无法解析轴 {axis.AxisName}。");
        }

        if (configStopOnAlarm(name))
        {
            return OperationResult.Fail($"轴 {name} 报警。");
        }

        if (_abortRequested)
        {
            return OperationResult.Fail(_abortReason ?? "安全中止");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_moveTimeout);
        try
        {
            OperationResult moved;
            try
            {
                moved = await _motion.MoveAbsoluteAsync(name, position, axis.SpeedName, waitForInPosition: true, timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (AxisStopUnconfirmedException)
            {
                throw;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return OperationResult.Fail($"轴 {name} 运动超时（{_moveTimeout.TotalSeconds:0} 秒）。");
            }

            if (!moved.Success)
            {
                if (IsAdapterCancelled(moved.Message) && !cancellationToken.IsCancellationRequested)
                {
                    return OperationResult.Fail($"轴 {name} 运动超时（{_moveTimeout.TotalSeconds:0} 秒）。");
                }

                return OperationResult.Fail(string.IsNullOrWhiteSpace(moved.Message)
                    ? $"轴 {name} 运动失败。"
                    : moved.Message);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult.Fail($"轴 {name} 运动超时（{_moveTimeout.TotalSeconds:0} 秒）。");
        }

        if (configStopOnAlarm(name))
        {
            return OperationResult.Fail($"轴 {name} 报警。");
        }

        return OperationResult.Ok();
    }

    private bool configStopOnAlarm(string axisName)
    {
        if (_config is not { StopOnAxisAlarm: true })
        {
            return false;
        }

        return _motion.GetAxisStatus(axisName)?.Alarm == true;
    }

    private void SampleAxisIfDue(BurnInConfig config, BurnInAxis axis, string target, double targetPos)
    {
        var nextCycle = _attemptedCycles + 1;
        if (!ShouldSample(config, nextCycle))
        {
            return;
        }

        var name = AgingPrecheck.ResolvedName(_motion.Config, axis);
        if (name is null)
        {
            return;
        }

        var status = _motion.GetAxisStatus(name);
        var hasEncoder = _motion.Config.Axes.FirstOrDefault(item => item.Name == name)?.IsHasEncoder == true;
        var actual = hasEncoder
            ? status?.EncoderPosition ?? status?.CommandPosition ?? 0
            : status?.CommandPosition ?? 0;
        RecordAccuracy(config, axis, name, target, targetPos, actual);
    }

    private void RecordAccuracy(
        BurnInConfig config,
        BurnInAxis axis,
        string axisName,
        string target,
        double targetPos,
        double actual)
    {
        var deviation = actual - targetPos;
        var pass = Math.Abs(deviation) <= config.AccuracyTolerance;
        var speed = _motion.Config.Speeds.FirstOrDefault(item => item.Name == axis.SpeedName);
        var axisInfo = _motion.Config.Axes.FirstOrDefault(item => item.Name == axisName);
        var record = new AccuracyRecord
        {
            Time = _clock.GetUtcNow().LocalDateTime,
            Cycle = _attemptedCycles + 1,
            AxisId = axisInfo?.Channel ?? axis.AxisIndex,
            AxisName = axisName,
            AxisGroup = axis.AxisGroup,
            Target = target,
            TargetPos = targetPos,
            ActualPos = actual,
            Deviation = deviation,
            Pass = pass,
            SpeedName = axis.SpeedName,
            SpeedValue = speed?.MoveVel ?? 0,
            LoadStatus = axis.LoadStatus,
        };

        lock (_gate)
        {
            _accuracy.Add(record);
            _current.Stats.AccuracyChecks++;
            if (!pass)
            {
                _current.Stats.AccuracyFails++;
            }
        }

        if (!pass)
        {
            Log("Warning", $"轴 {axisName} 定位超差：目标 {targetPos}，实际 {actual}，偏差 {deviation}。");
        }
    }

    private static bool ShouldSample(BurnInConfig config, int completedCycles) =>
        config.AccuracyTolerance > 0
        && config.AccuracySampleInterval > 0
        && completedCycles % config.AccuracySampleInterval == 0;

    private async Task FinishCompletedAsync()
    {
        TryTransition(
            [AgingEngineState.Running, AgingEngineState.Paused, AgingEngineState.Stopping],
            AgingEngineState.Stopping,
            AgingReasons.Completed,
            out _);
        var wrap = await WrapUpAsync(skipFinish: _config?.DryRun == true).ConfigureAwait(false);
        if (_abortRequested)
        {
            await FinishFaultedAsync(_abortReason ?? "安全中止", wrapUp: false).ConfigureAwait(false);
            return;
        }

        if (!wrap.Success)
        {
            await FinishFaultedAsync(wrap.Message, wrapUp: false).ConfigureAwait(false);
            return;
        }

        TryTransition([AgingEngineState.Stopping], AgingEngineState.Stopped, AgingReasons.WrappedUp, out _);
        CompleteSession(AgingFinalState.Completed, success: true, reason: null);
        Log("Information", "老化完成并已收尾。");
    }

    private async Task FinishStoppedAsync(bool userStop)
    {
        if (State == AgingEngineState.Prechecking)
        {
            TryTransition([AgingEngineState.Prechecking], AgingEngineState.Stopping, AgingReasons.UserStop, out _);
        }
        else if (State is AgingEngineState.Running or AgingEngineState.Paused)
        {
            TryTransition(
                [AgingEngineState.Running, AgingEngineState.Paused],
                AgingEngineState.Stopping,
                userStop ? AgingReasons.UserStop : AgingReasons.Stopped,
                out _);
        }

        var skipFinish = _skipFinishMove || _config?.DryRun == true;
        if (!skipFinish)
        {
            var stopped = await StopMotionAsync().ConfigureAwait(false);
            if (!stopped)
            {
                skipFinish = true;
                _skipFinishMove = true;
            }
        }

        if (State == AgingEngineState.Prechecking || (_current.CompletedCycles == 0 && _session is null && _config is null))
        {
            TryTransition([AgingEngineState.Stopping, AgingEngineState.Prechecking], AgingEngineState.Stopped, AgingReasons.StartCancelled, out _);
            _sessionDone?.TrySetResult();
            return;
        }

        var wrap = await WrapUpAsync(skipFinish || _abortRequested).ConfigureAwait(false);
        if (_abortRequested)
        {
            await FinishFaultedAsync(_abortReason ?? "安全中止", wrapUp: false).ConfigureAwait(false);
            return;
        }

        if (!wrap.Success)
        {
            await FinishFaultedAsync(wrap.Message, wrapUp: false).ConfigureAwait(false);
            return;
        }

        var reason = skipFinish && _skipFinishMove ? "减速停失败，未回起点。" : AgingReasons.WrappedUp;
        if (_skipFinishMove)
        {
            TryTransition([AgingEngineState.Stopping], AgingEngineState.Faulted, reason, out _);
            CompleteSession(AgingFinalState.Failed, success: false, reason);
            return;
        }

        TryTransition([AgingEngineState.Stopping], AgingEngineState.Stopped, reason, out _);
        CompleteSession(AgingFinalState.Stopped, success: true, reason: null);
        Log("Information", "老化已停止并收尾。");
    }

    private async Task FinishFaultedAsync(string reason, bool wrapUp, bool unconfirmed = false, bool unexpected = false)
    {
        if (State is AgingEngineState.Running or AgingEngineState.Paused or AgingEngineState.Prechecking)
        {
            TryTransition(
                [AgingEngineState.Running, AgingEngineState.Paused, AgingEngineState.Prechecking, AgingEngineState.Stopping],
                AgingEngineState.Stopping,
                reason,
                out _);
        }

        if (wrapUp && !_skipFinishMove && _config?.DryRun != true)
        {
            var stopped = await StopMotionAsync().ConfigureAwait(false);
            if (!stopped)
            {
                wrapUp = false;
                _skipFinishMove = true;
            }
        }
        else if (!wrapUp)
        {
            if (_abortRequested)
            {
                await StopMotionAsync().ConfigureAwait(false);
            }
            else
            {
                await EmergencyHaltAsync().ConfigureAwait(false);
            }
        }

        if (wrapUp && !_skipFinishMove && !_abortRequested)
        {
            var wrap = await WrapUpAsync(skipFinish: false).ConfigureAwait(false);
            if (_abortRequested)
            {
                reason = _abortReason ?? reason;
            }
            else if (!wrap.Success)
            {
                reason = wrap.Message;
            }
        }
        else
        {
            await CloseOutputsAsync().ConfigureAwait(false);
        }

        if (_abortRequested && !string.IsNullOrWhiteSpace(_abortReason))
        {
            reason = _abortReason;
        }

        unconfirmed |= reason.Contains("无法确认停稳", StringComparison.Ordinal);

        TryTransition(
            [AgingEngineState.Stopping, AgingEngineState.Running, AgingEngineState.Paused, AgingEngineState.Prechecking, AgingEngineState.Stopped],
            AgingEngineState.Faulted,
            reason,
            out _);
        CompleteSession(AgingFinalState.Failed, success: false, reason);
        Log("Error", reason);
        if (unconfirmed)
        {
            Raise(AlarmCode.AxisAlarm, AlarmSeverity.Critical, reason);
        }
        else if (unexpected)
        {
            Raise(AlarmCode.AxisAlarm, AlarmSeverity.Critical, reason);
        }
        else if (!_abortRequested && !_cycleFaultRaised)
        {
            Raise(AlarmCode.AxisAlarm, AlarmSeverity.Error, reason);
        }

        _cycleFaultRaised = false;
    }

    private async Task<OperationResult> WrapUpAsync(bool skipFinish)
    {
        _cycleFaultRaised = false;
        await CloseOutputsAsync().ConfigureAwait(false);
        if (skipFinish || _skipFinishMove || _abortRequested || _config is null || _config.SkipsFinishMove)
        {
            return _abortRequested
                ? OperationResult.Fail(_abortReason ?? "安全中止")
                : OperationResult.Ok();
        }

        var finishToken = _finishCts?.Token ?? CancellationToken.None;
        foreach (var axis in AgingPrecheck.FinishAxes(_config))
        {
            if (_skipFinishMove || _abortRequested || finishToken.IsCancellationRequested)
            {
                return OperationResult.Fail(_abortReason ?? "安全中止");
            }

            try
            {
                if (_abortRequested || finishToken.IsCancellationRequested)
                {
                    return OperationResult.Fail(_abortReason ?? "安全中止");
                }

                var moved = await MoveAxisAsync(axis, axis.StartPos, finishToken).ConfigureAwait(false);
                if (!moved.Success)
                {
                    Log("Error", moved.Message);
                    if (_abortRequested || finishToken.IsCancellationRequested)
                    {
                        return moved;
                    }

                    return FailCycle(AlarmCode.AxisAlarm, moved.Message);
                }
            }
            catch (OperationCanceledException) when (_abortRequested || finishToken.IsCancellationRequested)
            {
                return OperationResult.Fail(_abortReason ?? "安全中止");
            }
            catch (AxisStopUnconfirmedException ex)
            {
                _skipFinishMove = true;
                await EmergencyHaltAsync().ConfigureAwait(false);
                return OperationResult.Fail($"轴 {ex.AxisName} 无法确认停稳。");
            }
        }

        return OperationResult.Ok();
    }

    private async Task CloseOutputsAsync()
    {
        if (_config is null || _config.DryRun || !_motion.IsConnected)
        {
            return;
        }

        foreach (var name in AgingPrecheck.UsedDoNames(_config))
        {
            try
            {
                await _motion.WriteDoAsync(name, false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Error(ex, "关闭 DO {Name} 失败。", name);
            }
        }
    }

    private async Task<bool> StopMotionAsync()
    {
        if (!_motion.IsConnected)
        {
            return true;
        }

        try
        {
            var stopped = await _motion.StopAllAxesAsync(CancellationToken.None).ConfigureAwait(false);
            if (!stopped.Success)
            {
                await EmergencyHaltAsync().ConfigureAwait(false);
                return false;
            }

            return true;
        }
        catch (AxisStopUnconfirmedException)
        {
            await EmergencyHaltAsync().ConfigureAwait(false);
            return false;
        }
    }

    private async Task EmergencyHaltAsync()
    {
        if (!_motion.IsConnected)
        {
            return;
        }

        try
        {
            await _motion.EmergencyStopAllAsync(CancellationToken.None).ConfigureAwait(false);
            await _motion.CylindersOff(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "安全中止时急停失败。");
        }
    }

    private async Task<OperationResult> FailStartAsync(string detail)
    {
        Log("Error", detail);
        Raise(AlarmCode.PrecheckFailed, AlarmSeverity.Error, detail);
        TryTransition(
            [AgingEngineState.Prechecking, AgingEngineState.Stopping],
            AgingEngineState.Faulted,
            AgingReasons.StartFailed,
            out _);
        _sessionDone?.TrySetResult();
        return OperationResult.Fail(detail);
    }

    private async Task<OperationResult> CancelStartAsync()
    {
        if (_abortRequested)
        {
            var reason = _abortReason ?? "安全中止";
            TryTransition(
                [AgingEngineState.Prechecking, AgingEngineState.Stopping],
                AgingEngineState.Faulted,
                reason,
                out _);
            _sessionDone?.TrySetResult();
            await Task.CompletedTask.ConfigureAwait(false);
            return OperationResult.Fail(reason);
        }

        TryTransition(
            [AgingEngineState.Prechecking, AgingEngineState.Stopping],
            AgingEngineState.Stopped,
            AgingReasons.StartCancelled,
            out _);
        _sessionDone?.TrySetResult();
        await Task.CompletedTask.ConfigureAwait(false);
        return OperationResult.Fail(AgingReasons.StartCancelled);
    }

    private OperationResult LoadConfig()
    {
        try
        {
            var loaded = _store.Load();
            if (loaded.Status == BurnInLoadStatus.Missing)
            {
                return OperationResult.Fail("找不到老化配置 BurnIn.json。");
            }

            _config = loaded.Config;
            return OperationResult.Ok();
        }
        catch (InvalidDataException ex)
        {
            return OperationResult.Fail(string.IsNullOrWhiteSpace(ex.Message) ? "老化配置无法解析。" : ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail($"读取老化配置失败：{ex.Message}");
        }
    }

    private void BeginSession(BurnInConfig config)
    {
        var runId = Guid.NewGuid().ToString("N");
        _startedAt = _clock.GetUtcNow();
        _pausedTotal = TimeSpan.Zero;
        _pauseStartedAt = null;
        _attemptedCycles = 0;
        _cycleFaultRaised = false;
        var machine = _motion.Config.Machine;
        lock (_gate)
        {
            _current = new AgingRunData
            {
                RunId = runId,
                State = _state,
                Operator = _auth.Current?.UserName ?? "",
                RunMode = config.RunMode,
                PlannedCycles = config.RunMode == RunMode.Cycle ? config.RepeatTimes : null,
                PlannedDurationHours = config.RunMode == RunMode.Duration ? config.DurationHours : null,
                Message = _current.Message,
            };
            _session = new AgingSessionRecord
            {
                Id = runId,
                RecipeId = "BurnIn",
                RecipeName = "BurnIn",
                MachineType = machine.ControllerType,
                Operator = _current.Operator,
                StartTime = _startedAt,
                TotalCycles = config.RunMode == RunMode.Cycle ? config.RepeatTimes : 0,
                MachineId = machine.MachineId,
                MachineName = machine.Name,
                RunMode = config.RunMode,
                DurationHours = config.DurationHours,
                AccuracyTolerance = config.AccuracyTolerance,
                DryRun = config.DryRun,
            };
        }
    }

    private void CompleteSession(AgingFinalState finalState, bool success, string? reason)
    {
        AgingSessionRecord? session;
        lock (_gate)
        {
            if (_session is null)
            {
                session = null;
            }
            else
            {
                RefreshProgressUnlocked();
                _session.EndTime = _clock.GetUtcNow();
                _session.CompletedCycles = _current.CompletedCycles;
                _session.IsSuccess = success;
                _session.FailureReason = reason;
                _session.FinalState = StoredFinalState.From(finalState);
                _session.Stats = _current.Stats.Copy();
                _session.Events = [.. _runEvents];
                _session.AccuracyRecords = [.. _accuracy];
                _session.Faults = [.. _faults];
                session = _session;
            }

            _current.RunId = null;
        }

        if (session is not null)
        {
            Publish(new AgingSessionFinishedEvent(session));
        }

        PublishProgress();
    }

    private bool TryBeginStart(CancellationToken cancellationToken, out CancellationToken token, out string rejected)
    {
        AgingRunData snapshot;
        lock (_gate)
        {
            if (_state is not (AgingEngineState.Idle or AgingEngineState.Stopped or AgingEngineState.Faulted))
            {
                token = default;
                rejected = $"当前状态 {StateText(_state)} 不能切换到 {StateText(AgingEngineState.Prechecking)}。";
                return false;
            }

            if (_motion.ConnectionState is MotionConnectionState.Connecting or MotionConnectionState.Resetting)
            {
                token = default;
                rejected = BoardOperationGate.BusyMessage;
                return false;
            }

            ResetSessionUnlocked();
            _loop = null;
            _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _finishCts = new CancellationTokenSource();
            _sessionDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            token = _runCts.Token;

            _state = AgingEngineState.Prechecking;
            RefreshProgressUnlocked();
            _current.State = AgingEngineState.Prechecking;
            _current.Message = AgingReasons.UserStart;
            snapshot = _current.Copy();
            rejected = "";
        }

        InvokeStateChanged(AgingEngineState.Prechecking);
        InvokeProgress(snapshot);
        Publish(new AgingRunUpdatedEvent(snapshot));
        return true;
    }

    private void ResetSessionUnlocked()
    {
        _stopRequested = false;
        _abortRequested = false;
        _skipFinishMove = false;
        _abortReason = null;
        _consecutiveFailures = 0;
        _attemptedCycles = 0;
        _cycleFaultRaised = false;
        _config = null;
        _session = null;
        _runEvents.Clear();
        _accuracy.Clear();
        _faults.Clear();
        _pausedTotal = TimeSpan.Zero;
        _pauseStartedAt = null;
        _current = new AgingRunData
        {
            State = _state,
            Message = _current.Message,
        };
    }

    private bool TryTransition(
        AgingEngineState[] allowed,
        AgingEngineState next,
        string reason,
        out string rejected)
    {
        AgingEngineState previous;
        AgingRunData snapshot;
        lock (_gate)
        {
            previous = _state;
            if (Array.IndexOf(allowed, previous) < 0)
            {
                rejected = $"当前状态 {StateText(previous)} 不能切换到 {StateText(next)}。";
                return false;
            }

            _state = next;
            RefreshProgressUnlocked();
            _current.State = next;
            _current.Message = reason;
            snapshot = _current.Copy();
            rejected = "";
        }

        InvokeStateChanged(next);
        InvokeProgress(snapshot);
        Publish(new AgingRunUpdatedEvent(snapshot));
        return true;
    }

    private void PublishProgress()
    {
        AgingRunData snapshot;
        lock (_gate)
        {
            RefreshProgressUnlocked();
            snapshot = _current.Copy();
        }

        InvokeProgress(snapshot);
        Publish(new AgingRunUpdatedEvent(snapshot));
    }

    private void RefreshProgressUnlocked()
    {
        if (_state is AgingEngineState.Idle)
        {
            return;
        }

        _current.Elapsed = ElapsedUnlocked();
        if (_current.RunMode == RunMode.Cycle && _current.PlannedCycles is > 0)
        {
            _current.Progress = Math.Clamp(_attemptedCycles / (double)_current.PlannedCycles.Value, 0, 1);
            if (_current.Stats.AvgCycleSeconds > 0)
            {
                var remain = Math.Max(0, _current.PlannedCycles.Value - _attemptedCycles);
                _current.EstimatedRemaining = TimeSpan.FromSeconds(remain * _current.Stats.AvgCycleSeconds);
            }
        }
        else if (_current.RunMode == RunMode.Duration && _current.PlannedDurationHours is > 0)
        {
            var planned = TimeSpan.FromHours(_current.PlannedDurationHours.Value);
            _current.Progress = planned <= TimeSpan.Zero
                ? 0
                : Math.Clamp(_current.Elapsed.TotalMilliseconds / planned.TotalMilliseconds, 0, 1);
            var remain = planned - _current.Elapsed;
            _current.EstimatedRemaining = remain < TimeSpan.Zero ? TimeSpan.Zero : remain;
        }
    }

    private TimeSpan Elapsed()
    {
        lock (_gate)
        {
            return ElapsedUnlocked();
        }
    }

    private TimeSpan ElapsedUnlocked()
    {
        if (_startedAt == default)
        {
            return TimeSpan.Zero;
        }

        var now = _clock.GetUtcNow();
        var paused = _pausedTotal;
        if (_pauseStartedAt is { } pausedAt)
        {
            paused += now - pausedAt;
        }

        var elapsed = now - _startedAt - paused;
        return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
    }

    private static TimeSpan PlannedDuration(BurnInConfig config) =>
        TimeSpan.FromHours(Math.Max(0, config.DurationHours));

    private async Task WaitIfPausedAsync(CancellationToken cancellationToken)
    {
        while (State == AgingEngineState.Paused)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_stopRequested || _abortRequested)
            {
                return;
            }

            await Task.Delay(PausePollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool ShouldLeaveLoop() => _stopRequested || _abortRequested;

    private async Task WaitForSessionAsync(CancellationToken cancellationToken)
    {
        Task? done;
        lock (_gate)
        {
            done = _sessionDone?.Task;
        }

        if (done is not null)
        {
            await done.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static void CancelQuietly(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task DelayMsAsync(double delayMs, CancellationToken cancellationToken)
    {
        if (delayMs <= 0)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> HomeOneAsync(string axisName, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(AgingLimits.HomeTimeoutSeconds));
        var home = _motion.HomeAxisAsync(axisName, timeout.Token);
        try
        {
            while (!home.IsCompleted)
            {
                var blocked = HomeBlocked();
                if (blocked is not null)
                {
                    timeout.Cancel();
                    await ObserveHomeAsync(home).ConfigureAwait(false);
                    return OperationResult.Fail(blocked);
                }

                await Task.Delay(AgingLimits.HomePollInterval, cancellationToken).ConfigureAwait(false);
            }

            return await home.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timeout.Cancel();
            await ObserveHomeAsync(home).ConfigureAwait(false);
            return OperationResult.Fail($"轴 {axisName} 回零超时或已停止。");
        }
        catch (AxisStopUnconfirmedException)
        {
            throw;
        }
    }

    private static async Task ObserveHomeAsync(Task<OperationResult> home)
    {
        try
        {
            await home.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (AxisStopUnconfirmedException)
        {
            throw;
        }
    }

    private string? HomeBlocked()
    {
        var sample = _motion.ReadSafetySample();
        if (sample.ReadFailed)
        {
            return "安全信号读取失败。";
        }

        if (sample.EmergencyStop)
        {
            return "急停";
        }

        if (sample.SafetyCircuitOpen)
        {
            return "安全回路断开";
        }

        if (sample.DoorOpen == true)
        {
            return "安全门打开";
        }

        if (sample.GratingBlocked == true)
        {
            return "光栅遮挡";
        }

        if (!string.IsNullOrWhiteSpace(sample.BlockingReason))
        {
            return sample.BlockingReason;
        }

        return null;
    }

    private void Log(string level, string message)
    {
        var entry = new RunEvent
        {
            Time = _clock.GetUtcNow().LocalDateTime,
            Level = level,
            Message = message,
        };
        lock (_gate)
        {
            _runEvents.Add(entry);
        }

        InvokeRunLog(entry);
        Publish(entry);
        if (level == "Error")
        {
            _log.Error("{Message}", message);
        }
        else if (level == "Warning")
        {
            _log.Warning("{Message}", message);
        }
        else
        {
            _log.Information("{Message}", message);
        }
    }

    private OperationResult FailCycle(AlarmCode code, string message)
    {
        Raise(code, AlarmSeverity.Error, message);
        _cycleFaultRaised = true;
        return OperationResult.Fail(message);
    }

    private OperationResult FailIfCycleFault(OperationResult result, AlarmCode code, CancellationToken cancellationToken = default)
    {
        if (result.Success || IsCycleCancellation(result.Message, cancellationToken))
        {
            return result;
        }

        return FailCycle(code, result.Message);
    }

    /// <summary>
    /// 循环内动作的取消：用户停止会取消运行令牌。收尾在用户停止后仍要执行，不能把 <c>_stopRequested</c> 当成收尾取消。
    /// </summary>
    private bool IsCycleCancellation(string? message, CancellationToken cancellationToken) =>
        _abortRequested
        || cancellationToken.IsCancellationRequested
        || message == AgingReasons.UserStop
        || IsAdapterCancelled(message);

    private static bool IsAdapterCancelled(string? message) =>
        string.Equals(message, AdapterCancelled, StringComparison.Ordinal);

    private async Task DelayRetryAsync(CancellationToken cancellationToken)
    {
        if (_failedCycleRetryDelay <= TimeSpan.Zero)
        {
            return;
        }

        await Task.Delay(_failedCycleRetryDelay, cancellationToken).ConfigureAwait(false);
    }

    private void Raise(AlarmCode code, AlarmSeverity severity, string message)
    {
        RecordFault(code, message);
        try
        {
            _alarms.Raise(code, severity, message);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "老化告警发布失败。");
        }
    }

    private void RecordFault(AlarmCode code, string message)
    {
        lock (_gate)
        {
            if (_session is null)
            {
                return;
            }

            _faults.Add(new SessionFaultLog
            {
                Timestamp = _clock.GetUtcNow().LocalDateTime,
                Code = code.ToString(),
                Message = message,
            });
            _current.Stats.AlarmCount++;
        }
    }

    private void Publish<TPayload>(TPayload payload)
    {
        if (_events is null)
        {
            return;
        }

        try
        {
            _events.GetEvent<PubSubEvent<TPayload>>().Publish(payload);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "老化事件发布失败。");
        }
    }

    private void InvokeStateChanged(AgingEngineState state)
    {
        var handlers = StateChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<AgingEngineState>)handler).Invoke(state);
            }
            catch (Exception ex)
            {
                _log.Error(ex, "状态通知失败。");
            }
        }
    }

    private void InvokeProgress(AgingRunData data)
    {
        var handlers = ProgressUpdated;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<AgingRunData>)handler).Invoke(data);
            }
            catch (Exception ex)
            {
                _log.Error(ex, "进度通知失败。");
            }
        }
    }

    private void InvokeRunLog(RunEvent entry)
    {
        var handlers = RunLog;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<RunEvent>)handler).Invoke(entry);
            }
            catch (Exception ex)
            {
                _log.Error(ex, "运行日志通知失败。");
            }
        }
    }

    private static double AverageCycle(double previous, int count, double latest)
    {
        if (count <= 1)
        {
            return latest;
        }

        return ((previous * (count - 1)) + latest) / count;
    }

    private bool TryEnterBoard(BoardOperation operation, out string rejected)
    {
        if (_board is null || _board.TryEnter(operation))
        {
            rejected = "";
            return true;
        }

        rejected = BoardOperationGate.BusyMessage;
        return false;
    }

    private void ExitBoard(BoardOperation operation) => _board?.Exit(operation);

    private static string StateText(AgingEngineState state) => state switch
    {
        AgingEngineState.Idle => "空闲",
        AgingEngineState.Prechecking => "预检中",
        AgingEngineState.Running => "运行中",
        AgingEngineState.Paused => "已暂停",
        AgingEngineState.Stopping => "停止中",
        AgingEngineState.Stopped => "已停止",
        AgingEngineState.Faulted => "故障",
        _ => state.ToString(),
    };
}
