using System.Threading.Channels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Report;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Prism.Ioc;
using Serilog;

namespace AgingTool.Modules.History;

/// <summary>
/// 启动时清理过期精度明细并补记中断运行，然后订阅老化进度与结束事件。
/// 进度快照按运行合并为最新一条，并按 <see cref="AgingLimits.HistorySnapshotInterval"/> 节流落盘。
/// 结束事件排在该运行待写快照之后立即处理。报表服务在 <see cref="StartAsync"/> 时再解析，因为 History 模块初始化早于 Report 模块登记。
/// </summary>
public sealed class HistoryRecorder : IBackgroundService
{
    private readonly IHistoryService _history;
    private readonly IEventAggregator? _events;
    private readonly IContainerProvider? _container;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly string _programDirectory;
    private readonly object _gate = new();
    private readonly List<SubscriptionToken> _tokens = [];
    private readonly Dictionary<string, AgingSessionRecord> _runCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AgingRunData> _pendingProgress = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastProgressFlush = new(StringComparer.Ordinal);
    private readonly Queue<AgingSessionRecord> _finished = new();

    private IBurnInReportService? _reports;
    private Action<AgingRunUpdatedEvent>? _onRunUpdated;
    private Action<AgingSessionFinishedEvent>? _onSessionFinished;
    private Channel<bool>? _wake;
    private Task? _consumer;
    private CancellationTokenSource? _consumerCts;
    private bool _started;
    private bool _stopping;

    public HistoryRecorder(IHistoryService history)
        : this(history, events: null, container: null, reports: null, logger: null, time: null, programDirectory: null)
    {
    }

    public HistoryRecorder(IHistoryService history, IEventAggregator events, IContainerProvider container)
        : this(history, events, container, reports: null, logger: null, time: null, programDirectory: null)
    {
    }

    internal HistoryRecorder(
        IHistoryService history,
        IEventAggregator? events,
        IContainerProvider? container,
        IBurnInReportService? reports,
        ILogger? logger,
        TimeProvider? time,
        string? programDirectory)
    {
        ArgumentNullException.ThrowIfNull(history);
        _history = history;
        _events = events;
        _container = container;
        _reports = reports;
        _log = logger ?? Log.Logger;
        _time = time ?? TimeProvider.System;
        _programDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(programDirectory) ? AppContext.BaseDirectory : programDirectory);
    }

    /// <summary>
    /// 补记写出的每个结束日调用一次。未设置时，启动补记会走已解析的报表服务。
    /// </summary>
    public EndDayReportRefresh? RefreshEndDayReport { get; set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_started)
            {
                return;
            }
        }

        ResolveReports();
        _history.DeleteExpiredAccuracy();
        await _history.RecoverInterruptedAsync(RecoveryRefresh(), cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _stopping = false;
            if (_events is not null)
            {
                StartConsumer();
                Subscribe();
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Channel<bool>? wake;
        Task? consumer;
        CancellationTokenSource? consumerCts;
        lock (_gate)
        {
            if (!_started && _consumer is null)
            {
                return;
            }

            Unsubscribe();
            _stopping = true;
            wake = _wake;
            consumer = _consumer;
            consumerCts = _consumerCts;
            _wake = null;
            _consumer = null;
            _consumerCts = null;
            _started = false;
        }

        wake?.Writer.TryWrite(true);
        wake?.Writer.TryComplete();
        if (consumer is not null)
        {
            try
            {
                await consumer.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                consumerCts?.Cancel();
                throw;
            }
        }

        consumerCts?.Dispose();
        lock (_gate)
        {
            _pendingProgress.Clear();
            _finished.Clear();
            _runCache.Clear();
            _lastProgressFlush.Clear();
            _stopping = false;
        }
    }

    private void ResolveReports()
    {
        if (_reports is not null || _container is null)
        {
            return;
        }

        _reports = _container.Resolve<IBurnInReportService>();
    }

    private EndDayReportRefresh? RecoveryRefresh()
    {
        if (RefreshEndDayReport is not null)
        {
            return RefreshEndDayReport;
        }

        if (_reports is null)
        {
            return null;
        }

        return RefreshRecoveredDayAsync;
    }

    private async Task RefreshRecoveredDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await GenerateReportAsync(day, cancellationToken).ConfigureAwait(false);
    }

    private void StartConsumer()
    {
        _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropWrite,
            AllowSynchronousContinuations = false,
        });
        _consumerCts = new CancellationTokenSource();
        var reader = _wake.Reader;
        var token = _consumerCts.Token;
        _consumer = Task.Run(() => ConsumeAsync(reader, token), CancellationToken.None);
    }

    private void Subscribe()
    {
        if (_events is null)
        {
            return;
        }

        _onRunUpdated = OnRunUpdated;
        _onSessionFinished = OnSessionFinished;
        _tokens.Add(_events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Subscribe(
            _onRunUpdated,
            ThreadOption.PublisherThread,
            keepSubscriberReferenceAlive: true));
        _tokens.Add(_events.GetEvent<PubSubEvent<AgingSessionFinishedEvent>>().Subscribe(
            _onSessionFinished,
            ThreadOption.PublisherThread,
            keepSubscriberReferenceAlive: true));
    }

    private void Unsubscribe()
    {
        if (_events is null)
        {
            _tokens.Clear();
            return;
        }

        foreach (var token in _tokens)
        {
            token.Dispose();
        }

        _tokens.Clear();
        if (_onRunUpdated is not null)
        {
            _events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Unsubscribe(_onRunUpdated);
            _onRunUpdated = null;
        }

        if (_onSessionFinished is not null)
        {
            _events.GetEvent<PubSubEvent<AgingSessionFinishedEvent>>().Unsubscribe(_onSessionFinished);
            _onSessionFinished = null;
        }
    }

    private void OnRunUpdated(AgingRunUpdatedEvent payload)
    {
        try
        {
            if (payload?.Run is null || string.IsNullOrWhiteSpace(payload.Run.RunId))
            {
                return;
            }

            lock (_gate)
            {
                if (!_started || _stopping)
                {
                    return;
                }

                _pendingProgress[payload.Run.RunId] = payload.Run.Copy();
            }

            Wake();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "历史记录器接收运行进度失败。");
        }
    }

    private void OnSessionFinished(AgingSessionFinishedEvent payload)
    {
        try
        {
            if (payload?.Session is null || string.IsNullOrWhiteSpace(payload.Session.Id))
            {
                return;
            }

            lock (_gate)
            {
                if (!_started || _stopping)
                {
                    return;
                }

                _finished.Enqueue(CopySession(payload.Session));
            }

            Wake();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "历史记录器接收运行结束失败。");
        }
    }

    private void Wake()
    {
        Channel<bool>? wake;
        lock (_gate)
        {
            wake = _wake;
        }

        wake?.Writer.TryWrite(true);
    }

    private async Task ConsumeAsync(ChannelReader<bool> reader, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await DrainAsync(flushAll: false, cancellationToken).ConfigureAwait(false);

                bool stopping;
                lock (_gate)
                {
                    stopping = _stopping;
                }

                if (stopping)
                {
                    await DrainAsync(flushAll: true, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var delay = NextFlushDelay();
                if (delay <= TimeSpan.Zero)
                {
                    continue;
                }

                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var wake = WaitForWakeAsync(reader, waitCts.Token);
                var timer = delay == Timeout.InfiniteTimeSpan
                    ? Task.Delay(Timeout.InfiniteTimeSpan, waitCts.Token)
                    : Task.Delay(delay, waitCts.Token);
                await Task.WhenAny(wake, timer).ConfigureAwait(false);
                waitCts.Cancel();
                try
                {
                    await Task.WhenAll(wake, timer).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task WaitForWakeAsync(ChannelReader<bool> reader, CancellationToken cancellationToken)
    {
        while (await reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            while (reader.TryRead(out _))
            {
            }

            return;
        }
    }

    private async Task DrainAsync(bool flushAll, CancellationToken cancellationToken)
    {
        while (TryDequeueFinished(out var finished))
        {
            try
            {
                if (TryTakePending(finished.Id, out var pending))
                {
                    await PersistProgressAsync(pending, cancellationToken).ConfigureAwait(false);
                }

                await PersistFinishedAsync(finished, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Error(ex, "历史记录器写入失败。");
            }
        }

        foreach (var run in TakeDueProgress(flushAll))
        {
            try
            {
                await PersistProgressAsync(run, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Error(ex, "历史记录器写入失败。");
            }
        }
    }

    private bool TryDequeueFinished(out AgingSessionRecord session)
    {
        lock (_gate)
        {
            if (_finished.Count == 0)
            {
                session = null!;
                return false;
            }

            session = _finished.Dequeue();
            return true;
        }
    }

    private bool TryTakePending(string runId, out AgingRunData run)
    {
        lock (_gate)
        {
            if (_pendingProgress.Remove(runId, out var pending))
            {
                run = pending;
                return true;
            }
        }

        run = null!;
        return false;
    }

    private List<AgingRunData> TakeDueProgress(bool flushAll)
    {
        var due = new List<AgingRunData>();
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            foreach (var pair in _pendingProgress.ToArray())
            {
                if (!flushAll && !IsProgressDue(pair.Key, now))
                {
                    continue;
                }

                due.Add(pair.Value);
                _pendingProgress.Remove(pair.Key);
            }
        }

        return due;
    }

    private bool IsProgressDue(string runId, DateTimeOffset now)
    {
        if (!_lastProgressFlush.TryGetValue(runId, out var last))
        {
            return true;
        }

        return now - last >= AgingLimits.HistorySnapshotInterval;
    }

    private TimeSpan NextFlushDelay()
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_finished.Count > 0)
            {
                return TimeSpan.Zero;
            }

            if (_pendingProgress.Count == 0)
            {
                return Timeout.InfiniteTimeSpan;
            }

            TimeSpan? soonest = null;
            foreach (var runId in _pendingProgress.Keys)
            {
                if (IsProgressDue(runId, now))
                {
                    return TimeSpan.Zero;
                }

                var remain = AgingLimits.HistorySnapshotInterval - (now - _lastProgressFlush[runId]);
                if (soonest is null || remain < soonest)
                {
                    soonest = remain;
                }
            }

            return soonest ?? Timeout.InfiniteTimeSpan;
        }
    }

    private async Task PersistProgressAsync(AgingRunData run, CancellationToken cancellationToken)
    {
        var runId = run.RunId!;
        if (_runCache.TryGetValue(runId, out var cached) && cached.EndTime is not null)
        {
            return;
        }

        AgingSessionRecord session;
        if (_runCache.TryGetValue(runId, out var open))
        {
            session = CopySession(open);
        }
        else
        {
            var existing = FindStored(runId);
            if (existing?.EndTime is not null)
            {
                _runCache[runId] = existing;
                return;
            }

            session = existing ?? NewOpenSession(runId);
        }

        ApplyProgress(session, run);
        await _history.RecordSessionAsync(session, cancellationToken).ConfigureAwait(false);
        _runCache[runId] = CopySession(session);
        _lastProgressFlush[runId] = _time.GetUtcNow();
    }

    private async Task PersistFinishedAsync(AgingSessionRecord session, CancellationToken cancellationToken)
    {
        await _history.RecordSessionAsync(session, cancellationToken).ConfigureAwait(false);
        _runCache[session.Id] = CopySession(session);
        _pendingProgress.Remove(session.Id);

        if (session.EndTime is not { } end)
        {
            return;
        }

        await GenerateReportAsync(LocalDay(end), cancellationToken).ConfigureAwait(false);
    }

    private async Task GenerateReportAsync(DateOnly day, CancellationToken cancellationToken)
    {
        if (_reports is null)
        {
            return;
        }

        try
        {
            await _reports.GenerateAsync(day, cancellationToken).ConfigureAwait(false);
            var path = AppPaths.Combine(_programDirectory, AppPaths.DailyReportFile(day));
            _events?.GetEvent<PubSubEvent<AgingReportGeneratedEvent>>().Publish(
                new AgingReportGeneratedEvent(day, path, Success: true, "日报表已生成。"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "生成 {Day} 日报表失败。", day);
        }
    }

    private AgingSessionRecord? FindStored(string runId)
    {
        foreach (var record in _history.Query(new HistoryQuery()))
        {
            if (record.Id == runId)
            {
                return CopySession(record);
            }
        }

        return null;
    }

    private AgingSessionRecord NewOpenSession(string runId) => new()
    {
        Id = runId,
        RecipeId = "BurnIn",
        RecipeName = "BurnIn",
        StartTime = _time.GetUtcNow(),
    };

    private static void ApplyProgress(AgingSessionRecord session, AgingRunData run)
    {
        session.Operator = run.Operator;
        session.CompletedCycles = run.CompletedCycles;
        if (run.PlannedCycles is { } planned)
        {
            session.TotalCycles = planned;
        }

        session.RunMode = run.RunMode;
        if (run.PlannedDurationHours is { } hours)
        {
            session.DurationHours = hours;
        }

        session.Stats = run.Stats.Copy();
        session.EndTime = null;
        session.FinalState = null;
        session.IsSuccess = false;
    }

    private DateOnly LocalDay(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, _time.LocalTimeZone).DateTime);

    private static AgingSessionRecord CopySession(AgingSessionRecord session) => new()
    {
        Id = session.Id,
        RecipeId = session.RecipeId,
        RecipeName = session.RecipeName,
        MachineType = session.MachineType,
        Operator = session.Operator,
        StartTime = session.StartTime,
        EndTime = session.EndTime,
        TotalCycles = session.TotalCycles,
        CompletedCycles = session.CompletedCycles,
        IsSuccess = session.IsSuccess,
        FailureReason = session.FailureReason,
        Faults = session.Faults.Select(fault => new SessionFaultLog
        {
            Timestamp = fault.Timestamp,
            Code = fault.Code,
            Message = fault.Message,
        }).ToList(),
        MachineId = session.MachineId,
        MachineName = session.MachineName,
        RunMode = session.RunMode,
        DurationHours = session.DurationHours,
        FinalState = session.FinalState,
        Stats = session.Stats.Copy(),
        Events = session.Events.Select(item => new RunEvent
        {
            Time = item.Time,
            Level = item.Level,
            Message = item.Message,
        }).ToList(),
        AccuracyRecords = session.AccuracyRecords.Select(record => new AccuracyRecord
        {
            Time = record.Time,
            Cycle = record.Cycle,
            AxisId = record.AxisId,
            AxisName = record.AxisName,
            AxisGroup = record.AxisGroup,
            Target = record.Target,
            TargetPos = record.TargetPos,
            ActualPos = record.ActualPos,
            Deviation = record.Deviation,
            Pass = record.Pass,
            SpeedName = record.SpeedName,
            SpeedValue = record.SpeedValue,
            AccTime = record.AccTime,
            DecTime = record.DecTime,
            LoadStatus = record.LoadStatus,
            ExtensionData = record.ExtensionData is null
                ? null
                : new Dictionary<string, System.Text.Json.JsonElement>(record.ExtensionData),
        }).ToList(),
        AccuracyTolerance = session.AccuracyTolerance,
        DryRun = session.DryRun,
        ExtensionData = session.ExtensionData is null
            ? null
            : new Dictionary<string, System.Text.Json.JsonElement>(session.ExtensionData),
    };
}
