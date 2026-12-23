using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Serilog;

namespace AgingTool.Modules.Audit;

/// <summary>
/// 把 Auth、告警和老化关键事件写入操作日志，并在账号签名或账号文件告警时 Raise 告警。
/// 后台订阅使用 <see cref="ThreadOption.PublisherThread"/>，并保留订阅令牌，避免弱引用被回收。
/// </summary>
public sealed class AuditGlue : IBackgroundService
{
    private readonly IEventAggregator _events;
    private readonly IOperationLog _operationLog;
    private readonly IAlarmService _alarms;
    private readonly ILogger _log;
    private readonly object _gate = new();
    private readonly List<SubscriptionToken> _tokens = [];
    private AgingEngineState? _lastEngineState;
    private Dictionary<AlarmCode, AlarmInfo> _activeAlarms = [];
    private bool _started;

    public AuditGlue(IEventAggregator events, IOperationLog operationLog, IAlarmService alarms)
        : this(events, operationLog, alarms, null)
    {
    }

    internal AuditGlue(
        IEventAggregator events,
        IOperationLog operationLog,
        IAlarmService alarms,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(operationLog);
        ArgumentNullException.ThrowIfNull(alarms);
        _events = events;
        _operationLog = operationLog;
        _alarms = alarms;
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

            Subscribe<AuthAuditEvent>(OnAuth);
            Subscribe<AlarmChangedEvent>(OnAlarm);
            Subscribe<AgingRunUpdatedEvent>(OnRunUpdated);
            Subscribe<AgingSessionFinishedEvent>(OnSessionFinished);
            _started = true;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            foreach (var token in _tokens)
            {
                token.Dispose();
            }

            _tokens.Clear();
            _started = false;
            _lastEngineState = null;
            _activeAlarms = [];
        }

        return Task.CompletedTask;
    }

    private void Subscribe<TPayload>(Action<TPayload> handler)
    {
        var token = _events.GetEvent<PubSubEvent<TPayload>>().Subscribe(
            payload =>
            {
                try
                {
                    handler(payload);
                }
                catch (Exception ex)
                {
                    _log.Error(ex, "审计粘合处理 {Event} 失败。", typeof(TPayload).Name);
                }
            },
            ThreadOption.PublisherThread,
            keepSubscriberReferenceAlive: true);
        _tokens.Add(token);
    }

    private void OnAuth(AuthAuditEvent payload)
    {
        Record(
            payload.Category,
            payload.Action,
            payload.Detail,
            payload.Success,
            payload.UserName);

        if (payload.SignatureTampered)
        {
            _alarms.Raise(
                AlarmCode.AccountIntegrity,
                AlarmSeverity.Error,
                payload.Detail ?? "账号签名校验未通过。");
        }
        else if (payload.AccountFileNotice)
        {
            _alarms.Raise(
                AlarmCode.AccountIntegrity,
                AlarmSeverity.Warning,
                payload.Detail ?? "账号文件校验告警。");
        }
    }

    private void OnAlarm(AlarmChangedEvent payload)
    {
        var current = payload.Active.ToDictionary(alarm => alarm.Code);
        foreach (var alarm in payload.Active)
        {
            if (_activeAlarms.TryGetValue(alarm.Code, out var previous)
                && previous.Severity == alarm.Severity
                && previous.Message == alarm.Message)
            {
                continue;
            }

            Record(
                "告警",
                "产生告警",
                $"{alarm.Code} {alarm.Severity} {alarm.Message}",
                success: false,
                AuditUsers.System);
        }

        foreach (var code in _activeAlarms.Keys)
        {
            if (current.ContainsKey(code))
            {
                continue;
            }

            Record("告警", "清除告警", code.ToString(), success: true, AuditUsers.System);
        }

        _activeAlarms = current;
    }

    private void OnRunUpdated(AgingRunUpdatedEvent payload)
    {
        var state = payload.Run.State;
        if (_lastEngineState == state)
        {
            return;
        }

        _lastEngineState = state;
        Record(
            "老化",
            "状态",
            StateText(state),
            success: state is not AgingEngineState.Faulted,
            string.IsNullOrWhiteSpace(payload.Run.Operator) ? AuditUsers.System : payload.Run.Operator);
    }

    private void OnSessionFinished(AgingSessionFinishedEvent payload)
    {
        var session = payload.Session;
        Record(
            "老化",
            "结束",
            string.IsNullOrWhiteSpace(session.FailureReason)
                ? session.Id
                : session.Id + " " + session.FailureReason,
            session.IsSuccess,
            string.IsNullOrWhiteSpace(session.Operator) ? AuditUsers.System : session.Operator);
    }

    private void Record(string category, string action, string? detail, bool success, string? userName)
    {
        _operationLog.Record(new OperationLogWrite
        {
            Category = category,
            Action = action,
            Detail = detail,
            Success = success,
            UserName = userName,
        });
    }

    private static string StateText(AgingEngineState state) => state switch
    {
        AgingEngineState.Idle => "空闲",
        AgingEngineState.Prechecking => "预检",
        AgingEngineState.Running => "运行",
        AgingEngineState.Paused => "暂停",
        AgingEngineState.Stopping => "停止中",
        AgingEngineState.Stopped => "已停止",
        AgingEngineState.Faulted => "故障",
        _ => state.ToString(),
    };
}
