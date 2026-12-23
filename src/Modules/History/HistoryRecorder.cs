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
/// 写入经队列串行化。报表服务在 <see cref="StartAsync"/> 时再解析，因为 History 模块初始化早于 Report 模块登记。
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
    private readonly Dictionary<string, AgingSessionRecord> _openRuns = new(StringComparer.Ordinal);

    private IBurnInReportService? _reports;
    private Action<AgingRunUpdatedEvent>? _onRunUpdated;
    private Action<AgingSessionFinishedEvent>? _onSessionFinished;
    private Channel<RecorderWork>? _channel;
    private Task? _consumer;
    private CancellationTokenSource? _consumerCts;
    private bool _started;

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

            if (_events is not null)
            {
                StartConsumer();
                Subscribe();
            }

            _started = true;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Channel<RecorderWork>? channel;
        Task? consumer;
        CancellationTokenSource? consumerCts;
        lock (_gate)
        {
            if (!_started && _consumer is null)
            {
                return;
            }

            Unsubscribe();
            channel = _channel;
            consumer = _consumer;
            consumerCts = _consumerCts;
            _channel = null;
            _consumer = null;
            _consumerCts = null;
            _started = false;
            _openRuns.Clear();
        }

        channel?.Writer.TryComplete();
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
        _channel = Channel.CreateUnbounded<RecorderWork>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });
        _consumerCts = new CancellationTokenSource();
        var reader = _channel.Reader;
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

            Enqueue(new ProgressWork(payload.Run.Copy()));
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

            Enqueue(new FinishedWork(CopySession(payload.Session)));
        }
        catch (Exception ex)
        {
            _log.Error(ex, "历史记录器接收运行结束失败。");
        }
    }

    private void Enqueue(RecorderWork work)
    {
        Channel<RecorderWork>? channel;
        lock (_gate)
        {
            channel = _channel;
        }

        if (channel is null || !channel.Writer.TryWrite(work))
        {
            _log.Warning("历史记录器已停止，丢弃一条待写记录。");
        }
    }

    private async Task ConsumeAsync(ChannelReader<RecorderWork> reader, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var work in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await ProcessAsync(work, cancellationToken).ConfigureAwait(false);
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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task ProcessAsync(RecorderWork work, CancellationToken cancellationToken)
    {
        switch (work)
        {
            case ProgressWork progress:
                await PersistProgressAsync(progress.Run, cancellationToken).ConfigureAwait(false);
                break;
            case FinishedWork finished:
                await PersistFinishedAsync(finished.Session, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async Task PersistProgressAsync(AgingRunData run, CancellationToken cancellationToken)
    {
        var runId = run.RunId!;
        if (_openRuns.TryGetValue(runId, out var cached) && cached.EndTime is not null)
        {
            return;
        }

        var existing = FindStored(runId);
        if (existing?.EndTime is not null)
        {
            _openRuns[runId] = existing;
            return;
        }

        var session = existing ?? (_openRuns.TryGetValue(runId, out var open) ? CopySession(open) : NewOpenSession(runId));
        ApplyProgress(session, run);
        await _history.RecordSessionAsync(session, cancellationToken).ConfigureAwait(false);
        _openRuns[runId] = CopySession(session);
    }

    private async Task PersistFinishedAsync(AgingSessionRecord session, CancellationToken cancellationToken)
    {
        await _history.RecordSessionAsync(session, cancellationToken).ConfigureAwait(false);
        _openRuns[session.Id] = CopySession(session);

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

    private abstract record RecorderWork;

    private sealed record ProgressWork(AgingRunData Run) : RecorderWork;

    private sealed record FinishedWork(AgingSessionRecord Session) : RecorderWork;
}
