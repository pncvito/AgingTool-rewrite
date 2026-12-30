using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Safety;
using AgingTool.Shared.Kernel;
using Serilog;

namespace AgingTool.Modules.Aging;

/// <summary>
/// 板卡连接后每 20ms 扫描安全输入。急停立即生效，其它信号连续 3 次才确认。
/// 通讯心跳留在扫描循环内，约每秒一次。实现 <see cref="IBackgroundService"/>。
/// </summary>
public sealed class SafetyMonitor : IBackgroundService
{
    private readonly IMotionAdapter _motion;
    private readonly IAgingEngine _engine;
    private readonly IAlarmService _alarms;
    private readonly TowerLightService _towerLight;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;

    private readonly DebouncedSignal _eStop = new(1);
    private readonly DebouncedSignal _circuit = new(SafetyLimits.DebounceCount);
    private readonly DebouncedSignal _door = new(SafetyLimits.DebounceCount);
    private readonly DebouncedSignal _grating = new(SafetyLimits.DebounceCount);
    private readonly DebouncedSignal _stop = new(SafetyLimits.DebounceCount);
    private readonly DebouncedSignal _start = new(SafetyLimits.DebounceCount);
    private readonly DebouncedSignal _reset = new(SafetyLimits.DebounceCount);

    private readonly object _gate = new();
    private CancellationTokenSource? _loopCts;
    private Task? _loop;
    private bool _started;
    private bool _wasConnected;
    private bool _disconnectHandled;
    private int _scansSinceLinkCheck;
    private int _readFailures;
    private int _readSuccesses;
    private bool _readFailureLatched;
    private bool _readFailureAborted;
    private AgingEngineState? _lastEngineState;
    private bool _eStopHandled;
    private bool _circuitHandled;
    private bool _doorHandled;
    private bool _gratingHandled;
    private int _remainingStopRetries;
    private Task? _abortFollowUp;
    private readonly List<Task> _background = [];

    public SafetyMonitor(
        IMotionAdapter motion,
        IAgingEngine engine,
        IAlarmService alarms,
        TowerLightService towerLight)
        : this(motion, engine, alarms, towerLight, TimeProvider.System, null)
    {
    }

    internal SafetyMonitor(
        IMotionAdapter motion,
        IAgingEngine engine,
        IAlarmService alarms,
        TowerLightService towerLight,
        TimeProvider clock,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(alarms);
        ArgumentNullException.ThrowIfNull(towerLight);
        ArgumentNullException.ThrowIfNull(clock);
        _motion = motion;
        _engine = engine;
        _alarms = alarms;
        _towerLight = towerLight;
        _clock = clock;
        _log = logger ?? Log.Logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_started)
            {
                return Task.CompletedTask;
            }

            _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _loop = RunAsync(_loopCts.Token);
            _started = true;
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? loop;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (!_started)
            {
                loop = null;
                cts = null;
            }
            else
            {
                loop = _loop;
                cts = _loopCts;
                _started = false;
                _loop = null;
                _loopCts = null;
            }
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        if (loop is not null)
        {
            try
            {
                await loop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            catch (OperationCanceledException)
            {
                throw;
            }
        }

        cts?.Dispose();
        await DrainBackgroundAsync(cancellationToken).ConfigureAwait(false);
        await _towerLight.TurnOffAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>执行一次扫描。未连接时只处理掉线，不读安全输入。</summary>
    internal async Task ScanOnceAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        bool connected;
        try
        {
            connected = _motion.IsConnected;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "读取板卡连接状态失败。");
            return;
        }

        if (!connected)
        {
            await HandleDisconnectAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_wasConnected)
        {
            ResetScanState();
            _towerLight.InvalidateOutputs();
        }

        _wasConnected = true;
        _disconnectHandled = false;

        _scansSinceLinkCheck++;
        if (_scansSinceLinkCheck >= SafetyLimits.LinkCheckEveryScans)
        {
            _scansSinceLinkCheck = 0;
            try
            {
                _motion.PulseHeartbeat();
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "通讯心跳失败。");
            }

            if (!_motion.IsConnected)
            {
                await HandleDisconnectAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
        }

        SafetySample sample;
        try
        {
            sample = _motion.ReadSafetySample();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "读取安全输入异常。");
            sample = new SafetySample { ReadFailed = true };
        }

        if (sample.ReadFailed)
        {
            await HandleReadFailureAsync(cancellationToken).ConfigureAwait(false);
            await RefreshTowerAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        HandleReadSuccess();

        var doorOpen = IsDoorTripped(sample);
        var gratingBlocked = IsGratingTripped(sample);
        var circuitOpen = sample.SafetyCircuitConfigured && sample.SafetyCircuitOpen;

        _eStop.Update(sample.EmergencyStop);
        _circuit.Update(circuitOpen);
        _door.Update(doorOpen);
        _grating.Update(gratingBlocked);
        _stop.Update(sample.Stop);
        _start.Update(sample.Start);
        _reset.Update(sample.Reset);

        var state = ReadEngineState();
        var enteredRunning = state == AgingEngineState.Running && _lastEngineState != AgingEngineState.Running;
        _lastEngineState = state;

        if (_reset.Rose)
        {
            _alarms.ClearAll();
        }

        var retryEmergency = (_eStop.Stable && _eStopHandled && !enteredRunning)
            || (_circuit.Stable && _circuitHandled && !enteredRunning);

        if (_eStop.Stable)
        {
            await HandleEmergencyStopAsync(state, enteredRunning, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _eStopHandled = false;
        }

        if (_circuit.Stable)
        {
            await HandleSafetyCircuitAsync(state, enteredRunning, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _circuitHandled = false;
        }

        if (!_eStop.Stable && !_circuit.Stable)
        {
            Volatile.Write(ref _remainingStopRetries, 0);
        }
        else if (retryEmergency)
        {
            await RetryEmergencyStopAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_door.Stable)
        {
            HandleDoor(state, enteredRunning, sample);
        }
        else
        {
            _doorHandled = false;
        }

        if (_grating.Stable)
        {
            HandleGrating(state, enteredRunning);
        }
        else
        {
            _gratingHandled = false;
        }

        if (_stop.Rose && IsAgingActive(state) && state != AgingEngineState.Stopping)
        {
            Fire(() => _engine.StopAsync(), "停止老化");
        }

        if (_start.Rose && state == AgingEngineState.Paused)
        {
            Fire(() => _engine.ResumeAsync(), "继续老化");
        }

        KeepSafetyAlarms(sample, state);
        await RefreshTowerAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await ScanOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.Error(ex, "安全扫描失败。");
            }

            try
            {
                await Task.Delay(SafetyLimits.ScanInterval, _clock, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task HandleDisconnectAsync(CancellationToken cancellationToken)
    {
        // 原版未连接时只复位信号，不报掉线。复位中、主动断开同样不是链路失败。
        // 重写版心跳失败会把状态置为 Failed 并关卡，因此只在 Failed 时报通讯中断。
        if (_motion.ConnectionState == MotionConnectionState.Failed && !_disconnectHandled)
        {
            _alarms.Raise(AlarmCode.CommunicationLost, AlarmSeverity.Critical, "运动控制卡通讯中断。");
            if (IsAgingActive(ReadEngineState()))
            {
                FireAbort("运动控制卡通讯中断", "通讯中断中止老化");
            }

            _disconnectHandled = true;
        }

        _wasConnected = false;
        ResetDebouncers();
        await RefreshTowerAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleReadFailureAsync(CancellationToken cancellationToken)
    {
        _readSuccesses = 0;
        _readFailures++;
        if (_readFailures < SafetyLimits.SafetyReadFailureLimit)
        {
            return;
        }

        _alarms.Raise(AlarmCode.SafetyReadFailed, AlarmSeverity.Critical, "安全输入连续读取失败。");
        _readFailureLatched = true;

        var state = ReadEngineState();
        if (!IsAgingActive(state))
        {
            _readFailureAborted = false;
            return;
        }

        if (_readFailureAborted)
        {
            return;
        }

        _readFailureAborted = true;
        FireAbort("安全输入连续读取失败", "安全输入读取失败中止老化");
    }

    private void HandleReadSuccess()
    {
        _readFailures = 0;
        if (!_readFailureLatched && !_alarms.IsActive(AlarmCode.SafetyReadFailed))
        {
            _readSuccesses = 0;
            return;
        }

        _readSuccesses++;
        if (_readSuccesses < SafetyLimits.SafetyReadRecoveryCount)
        {
            return;
        }

        _readFailureLatched = false;
        _readFailureAborted = false;
        _readSuccesses = 0;
        _alarms.Clear(AlarmCode.SafetyReadFailed);
    }

    private async Task HandleEmergencyStopAsync(
        AgingEngineState? state,
        bool enteredRunning,
        CancellationToken cancellationToken)
    {
        _alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停已按下。");
        if (_eStopHandled && !enteredRunning)
        {
            return;
        }

        _eStopHandled = true;
        await EmergencyAsync("急停", state, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleSafetyCircuitAsync(
        AgingEngineState? state,
        bool enteredRunning,
        CancellationToken cancellationToken)
    {
        _alarms.Raise(AlarmCode.SafetyInterlock, AlarmSeverity.Critical, "安全回路断开。");
        if (_circuitHandled && !enteredRunning)
        {
            return;
        }

        _circuitHandled = true;
        await EmergencyAsync("安全回路断开", state, cancellationToken).ConfigureAwait(false);
    }

    private async Task EmergencyAsync(string reason, AgingEngineState? state, CancellationToken cancellationToken)
    {
        Task? abort = AbortInFlight() ? _abortFollowUp : null;
        if (abort is null && IsAgingActive(state))
        {
            abort = StartAbort(reason, $"{reason}中止老化");
        }

        await EmergencyStopHardwareAsync(cancellationToken, trackRetries: true).ConfigureAwait(false);
        if (abort is not null)
        {
            Track(AfterAbortAsync(abort, reason));
        }
    }

    private void HandleDoor(AgingEngineState? state, bool enteredRunning, SafetySample sample)
    {
        var busy = IsAgingActive(state);
        var reason = DoorReason(sample);
        if (_doorHandled && !enteredRunning)
        {
            return;
        }

        _doorHandled = true;
        var level = busy ? AlarmSeverity.Critical : AlarmSeverity.Warning;
        _alarms.Raise(AlarmCode.SafetyDoorOpen, level, reason);
        if (busy)
        {
            if (!AbortInFlight())
            {
                FireAbort(reason, "安全门中止老化");
            }

            return;
        }

        Fire(() => StopAllAxesAsync(reason, CancellationToken.None), $"{reason}：减速停止所有轴");
    }

    private void HandleGrating(AgingEngineState? state, bool enteredRunning)
    {
        var busy = IsAgingActive(state);
        const string reason = "安全光栅被遮挡";
        if (_gratingHandled && !enteredRunning)
        {
            return;
        }

        _gratingHandled = true;
        var level = busy ? AlarmSeverity.Critical : AlarmSeverity.Warning;
        _alarms.Raise(AlarmCode.SafetyGratingBlocked, level, reason);
        if (busy)
        {
            if (!AbortInFlight())
            {
                FireAbort(reason, "光栅中止老化");
            }

            return;
        }

        Fire(() => StopAllAxesAsync(reason, CancellationToken.None), $"{reason}：减速停止所有轴");
    }

    private void KeepSafetyAlarms(SafetySample sample, AgingEngineState? state)
    {
        if (!_eStop.Stable && !_circuit.Stable && !_door.Stable && !_grating.Stable)
        {
            return;
        }

        if (_eStop.Stable)
        {
            RaiseIfNeeded(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停已按下。");
        }

        if (_circuit.Stable)
        {
            RaiseIfNeeded(AlarmCode.SafetyInterlock, AlarmSeverity.Critical, "安全回路断开。");
        }

        var level = IsAgingActive(state) ? AlarmSeverity.Critical : AlarmSeverity.Warning;
        if (_door.Stable && sample.OpenDoors.Count > 0)
        {
            RaiseIfNeeded(AlarmCode.SafetyDoorOpen, level, DoorReason(sample));
        }

        if (_grating.Stable)
        {
            RaiseIfNeeded(AlarmCode.SafetyGratingBlocked, level, "安全光栅被遮挡");
        }
    }

    private void RaiseIfNeeded(AlarmCode code, AlarmSeverity severity, string message)
    {
        foreach (var alarm in _alarms.Active)
        {
            if (alarm.Code == code && alarm.Severity == severity)
            {
                return;
            }
        }

        _alarms.Raise(code, severity, message);
    }

    private static string DoorReason(SafetySample sample) =>
        sample.OpenDoors.Count > 0 ? $"安全门打开：{string.Join("、", sample.OpenDoors)}" : "安全门打开";

    private async Task<bool> EmergencyStopHardwareAsync(CancellationToken cancellationToken, bool trackRetries)
    {
        var stopped = await TryEmergencyStopAsync(cancellationToken).ConfigureAwait(false);
        if (trackRetries)
        {
            Volatile.Write(ref _remainingStopRetries, stopped ? 0 : SafetyLimits.EmergencyStopRetryCount);
        }

        try
        {
            var cylinders = await _motion.CylindersOff(cancellationToken).ConfigureAwait(false);
            if (!cylinders.Success)
            {
                _log.Warning("关闭气缸失败：{Message}", cylinders.Message);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "关闭气缸异常。");
        }

        return stopped;
    }

    private async Task<bool> TryEmergencyStopAsync(CancellationToken cancellationToken)
    {
        try
        {
            var stopped = await _motion.EmergencyStopAllAsync(cancellationToken).ConfigureAwait(false);
            if (stopped.Success)
            {
                return true;
            }

            _alarms.Raise(
                AlarmCode.EmergencyStopCommandFailed,
                AlarmSeverity.Critical,
                string.IsNullOrWhiteSpace(stopped.Message) ? "全轴急停失败。" : stopped.Message);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error(ex, "全轴急停异常。");
            _alarms.Raise(AlarmCode.EmergencyStopCommandFailed, AlarmSeverity.Critical, "全轴急停失败。");
            return false;
        }
    }

    private async Task RetryEmergencyStopAsync(CancellationToken cancellationToken)
    {
        var remaining = Volatile.Read(ref _remainingStopRetries);
        if (remaining <= 0 || Interlocked.CompareExchange(ref _remainingStopRetries, remaining - 1, remaining) != remaining)
        {
            return;
        }

        if (await TryEmergencyStopAsync(cancellationToken).ConfigureAwait(false))
        {
            Volatile.Write(ref _remainingStopRetries, 0);
        }
    }

    private async Task AfterAbortAsync(Task abort, string reason)
    {
        try
        {
            await abort.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "{Reason}：中止老化失败。", reason);
        }

        await EmergencyStopHardwareAsync(CancellationToken.None, trackRetries: false).ConfigureAwait(false);
    }

    private async Task StopAllAxesAsync(string reason, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _motion.StopAllAxesAsync(cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                _log.Warning("{Reason}：减速停轴失败：{Message}", reason, result.Message);
                await EscalateStopAsync(reason, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (AxisStopUnconfirmedException ex)
        {
            _log.Warning(ex, "{Reason}：减速停轴无法确认停稳。", reason);
            await EscalateStopAsync(reason, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "{Reason}：减速停轴异常。", reason);
            await EscalateStopAsync(reason, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task EscalateStopAsync(string reason, CancellationToken cancellationToken)
    {
        _log.Warning("{Reason}：停轴无法确认，升级为全轴急停。", reason);
        await EmergencyStopHardwareAsync(cancellationToken, trackRetries: false).ConfigureAwait(false);
    }

    private async Task CallEngineAsync(Func<Task> call, string action)
    {
        try
        {
            await call().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "{Action}失败。", action);
        }
    }

    private bool AbortInFlight() => _abortFollowUp is { IsCompleted: false };

    private Task StartAbort(string reason, string action)
    {
        var abort = CallEngineAsync(() => _engine.AbortAsync(reason), action);
        _abortFollowUp = abort;
        Track(abort);
        return abort;
    }

    private void FireAbort(string reason, string action) => _abortFollowUp = StartAbort(reason, action);

    private void Fire(Func<Task> action, string what) => Track(CallEngineAsync(action, what));

    private void Track(Task task)
    {
        lock (_gate)
        {
            _background.RemoveAll(item => item.IsCompleted);
            _background.Add(task);
        }
    }

    private async Task DrainBackgroundAsync(CancellationToken cancellationToken)
    {
        Task[] pending;
        lock (_gate)
        {
            pending = [.. _background];
            _background.Clear();
        }

        foreach (var task in pending)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _log.Warning("安全监控关闭时后台动作未在取消前结束。");
                return;
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "安全监控后台动作失败。");
            }
        }
    }

    private async Task RefreshTowerAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _towerLight.RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "刷新三色灯失败。");
        }
    }

    private bool IsDoorTripped(SafetySample sample)
    {
        if (sample.DoorOpen != true)
        {
            return false;
        }

        try
        {
            return _motion.Config.IsDoorEnable;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private bool IsGratingTripped(SafetySample sample)
    {
        if (sample.GratingBlocked != true)
        {
            return false;
        }

        try
        {
            return _motion.Config.IsGratingEnable;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private AgingEngineState? ReadEngineState()
    {
        try
        {
            return _engine.State;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "读取老化状态失败。");
            return _lastEngineState;
        }
    }

    private void ResetScanState()
    {
        _scansSinceLinkCheck = 0;
        _readFailures = 0;
        _readSuccesses = 0;
        _readFailureLatched = false;
        _readFailureAborted = false;
        ResetDebouncers();
        _eStopHandled = false;
        _circuitHandled = false;
        _doorHandled = false;
        _gratingHandled = false;
        Volatile.Write(ref _remainingStopRetries, 0);
    }

    private void ResetDebouncers()
    {
        _eStop.Reset();
        _circuit.Reset();
        _door.Reset();
        _grating.Reset();
        _stop.Reset();
        _start.Reset();
        _reset.Reset();
    }

    private static bool IsAgingActive(AgingEngineState? state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;
}
