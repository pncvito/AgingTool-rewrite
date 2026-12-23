using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Serilog;

namespace AgingTool.Modules.Audit;

/// <summary>
/// 把 Auth、告警和老化状态变化写入操作日志。
/// 后台订阅使用 <see cref="ThreadOption.PublisherThread"/>，并保留订阅令牌，避免弱引用被回收。
/// </summary>
public sealed class AuditGlue : IBackgroundService
{
    private readonly IEventAggregator _events;
    private readonly IOperationLog _operationLog;
    private readonly IAuthService _auth;
    private readonly ILogger _log;
    private readonly object _gate = new();
    private readonly List<SubscriptionToken> _tokens = [];
    private AgingEngineState? _lastEngineState;
    private Dictionary<AlarmCode, AlarmInfo> _activeAlarms = [];
    private bool _started;

    public AuditGlue(IEventAggregator events, IOperationLog operationLog, IAuthService auth)
        : this(events, operationLog, auth, null)
    {
    }

    internal AuditGlue(
        IEventAggregator events,
        IOperationLog operationLog,
        IAuthService auth,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(operationLog);
        ArgumentNullException.ThrowIfNull(auth);
        _events = events;
        _operationLog = operationLog;
        _auth = auth;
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
                "告警产生",
                $"[{SeverityText(alarm.Severity)}] {alarm.Message}",
                success: alarm.Severity == AlarmSeverity.Warning,
                AuditUsers.System);
        }

        foreach (var previous in _activeAlarms.Values)
        {
            if (current.ContainsKey(previous.Code))
            {
                continue;
            }

            Record("告警", "告警清除", previous.Message, success: true, AuditUsers.System);
        }

        _activeAlarms = current;
    }

    private void OnRunUpdated(AgingRunUpdatedEvent payload)
    {
        var newState = payload.Run.State;
        var oldState = _lastEngineState;
        if (oldState == newState)
        {
            return;
        }

        _lastEngineState = newState;
        var reason = payload.Run.Message;
        if (oldState == AgingEngineState.Prechecking
            && reason is "启动失败" or "启动已取消" or "引擎已释放")
        {
            Record("老化", "开始老化失败", reason, success: false, AuditUsers.System);
            return;
        }

        var (action, byUser, success) = MapState(newState, reason);
        Record(
            "老化",
            action,
            reason,
            success,
            byUser ? CurrentUserOrSystem() : AuditUsers.System);
    }

    private string CurrentUserOrSystem()
    {
        var name = _auth.Current?.UserName;
        return string.IsNullOrWhiteSpace(name) ? AuditUsers.System : name;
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

    private static (string Action, bool ByUser, bool Success) MapState(AgingEngineState state, string? reason) => state switch
    {
        AgingEngineState.Prechecking => ("开始老化", true, true),
        AgingEngineState.Running => ("老化运行中", false, true),
        AgingEngineState.Paused => ("老化暂停", true, true),
        AgingEngineState.Stopping => ("停止老化", reason == "用户停止", true),
        AgingEngineState.Stopped => ("老化结束", false, true),
        AgingEngineState.Faulted => ("老化故障结束", false, false),
        _ => (state.ToString(), false, true),
    };

    private static string SeverityText(AlarmSeverity severity) => severity switch
    {
        AlarmSeverity.Warning => "警告",
        AlarmSeverity.Error => "错误",
        AlarmSeverity.Critical => "严重",
        _ => severity.ToString(),
    };
}
