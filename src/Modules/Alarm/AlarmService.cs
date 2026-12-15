using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Events;
using Prism.Events;
using Serilog;

namespace AgingTool.Modules.Alarm;

/// <summary>
/// 活动告警。同一代码只保留一条。更低严重度的再次 Raise 被忽略。
/// 代码、严重度和文本都相同的再次 Raise 不改时间，也不通知。
/// 消音不删除告警；没有活动告警时消音无效。
/// 只有新代码或严重度升高会取消消音。清除最后一条或全部清除时取消消音。
/// </summary>
public sealed class AlarmService : IAlarmService
{
    private static readonly IReadOnlyList<AlarmInfo> Empty = Array.AsReadOnly(Array.Empty<AlarmInfo>());

    private readonly object _state = new();
    private readonly object _notify = new();
    private readonly IEventAggregator? _events;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ILogger _log;
    private readonly List<AlarmInfo> _alarms = [];
    private IReadOnlyList<AlarmInfo> _active = Empty;
    private AlarmSeverity? _highest;
    private bool _muted;
    private Action? _changed;

    public AlarmService(IEventAggregator? eventAggregator = null)
        : this(eventAggregator, static () => DateTimeOffset.UtcNow, null)
    {
    }

    internal AlarmService(IEventAggregator? eventAggregator, Func<DateTimeOffset> clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _events = eventAggregator;
        _clock = clock;
        _log = logger ?? Log.Logger;
    }

    public IReadOnlyList<AlarmInfo> Active
    {
        get
        {
            lock (_state)
            {
                return _active;
            }
        }
    }

    public AlarmSeverity? HighestSeverity
    {
        get
        {
            lock (_state)
            {
                return _highest;
            }
        }
    }

    public bool IsMuted
    {
        get
        {
            lock (_state)
            {
                return _muted;
            }
        }
    }

    public event Action? Changed
    {
        add
        {
            lock (_state)
            {
                _changed += value;
            }
        }
        remove
        {
            lock (_state)
            {
                _changed -= value;
            }
        }
    }

    public void Raise(AlarmCode code, AlarmSeverity severity, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        ThrowIfUndefined(code, nameof(code));
        ThrowIfUndefined(severity, nameof(severity));

        Change(() =>
        {
            var index = IndexOf(code);
            if (index >= 0)
            {
                var current = _alarms[index];
                if (severity < current.Severity ||
                    (severity == current.Severity && message == current.Message))
                {
                    return false;
                }

                var escalated = severity > current.Severity;
                _alarms.RemoveAt(index);
                InsertOrdered(new AlarmInfo
                {
                    Code = code,
                    Severity = severity,
                    Message = message,
                    RaisedAt = _clock(),
                });
                if (escalated)
                {
                    _muted = false;
                }

                RememberSnapshot();
                return true;
            }

            InsertOrdered(new AlarmInfo
            {
                Code = code,
                Severity = severity,
                Message = message,
                RaisedAt = _clock(),
            });
            _muted = false;
            RememberSnapshot();
            return true;
        });
    }

    public bool IsActive(AlarmCode code)
    {
        ThrowIfUndefined(code, nameof(code));
        lock (_state)
        {
            return IndexOf(code) >= 0;
        }
    }

    public void Clear(AlarmCode code)
    {
        ThrowIfUndefined(code, nameof(code));
        Change(() =>
        {
            var index = IndexOf(code);
            if (index < 0)
            {
                return false;
            }

            _alarms.RemoveAt(index);
            if (_alarms.Count == 0)
            {
                _muted = false;
            }

            RememberSnapshot();
            return true;
        });
    }

    public void ClearAll()
    {
        Change(() =>
        {
            if (_alarms.Count == 0)
            {
                if (!_muted)
                {
                    return false;
                }

                _muted = false;
                return true;
            }

            _alarms.Clear();
            _muted = false;
            RememberSnapshot();
            return true;
        });
    }

    public void Mute()
    {
        Change(() =>
        {
            if (_muted || _alarms.Count == 0)
            {
                return false;
            }

            _muted = true;
            return true;
        });
    }

    /// <summary>
    /// 通知锁包住状态更新和发送，订阅者按提交顺序看到快照。
    /// 发送时不持有状态锁，订阅者可以再读、再改告警。
    /// </summary>
    private void Change(Func<bool> change)
    {
        lock (_notify)
        {
            Dispatch(Update(change));
        }
    }

    private (Action? Changed, AlarmChangedEvent? Payload) Update(Func<bool> change)
    {
        lock (_state)
        {
            if (!change())
            {
                return (null, null);
            }

            return (_changed, new AlarmChangedEvent(_active, _highest, _muted));
        }
    }

    private void InsertOrdered(AlarmInfo alarm)
    {
        var insertAt = _alarms.Count;
        while (insertAt > 0 && _alarms[insertAt - 1].RaisedAt > alarm.RaisedAt)
        {
            insertAt--;
        }

        _alarms.Insert(insertAt, alarm);
    }

    private int IndexOf(AlarmCode code)
    {
        for (var i = 0; i < _alarms.Count; i++)
        {
            if (_alarms[i].Code == code)
            {
                return i;
            }
        }

        return -1;
    }

    private void RememberSnapshot()
    {
        if (_alarms.Count == 0)
        {
            _active = Empty;
            _highest = null;
            return;
        }

        var copy = new AlarmInfo[_alarms.Count];
        _alarms.CopyTo(copy);
        _active = Array.AsReadOnly(copy);

        var highest = copy[0].Severity;
        for (var i = 1; i < copy.Length; i++)
        {
            if (copy[i].Severity > highest)
            {
                highest = copy[i].Severity;
            }
        }

        _highest = highest;
    }

    private void Dispatch((Action? Changed, AlarmChangedEvent? Payload) notice)
    {
        if (notice.Payload is null)
        {
            return;
        }

        InvokeChanged(notice.Changed);
        Publish(notice.Payload);
    }

    private void InvokeChanged(Action? changed)
    {
        if (changed is null)
        {
            return;
        }

        foreach (var handler in changed.GetInvocationList())
        {
            try
            {
                ((Action)handler).Invoke();
            }
            catch (Exception ex)
            {
                _log.Error(ex, "告警状态通知失败。");
            }
        }
    }

    private void Publish(AlarmChangedEvent payload)
    {
        if (_events is null)
        {
            return;
        }

        try
        {
            _events.GetEvent<PubSubEvent<AlarmChangedEvent>>().Publish(payload);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "告警事件发布失败。");
        }
    }

    private static void ThrowIfUndefined<TEnum>(TEnum value, string name)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "未定义的告警枚举值。");
        }
    }
}
