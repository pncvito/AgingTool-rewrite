using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Events;
using Prism.Events;

namespace AgingTool.Modules.Alarm;

/// <summary>
/// 活动告警。同一代码只保留一条；再次 Raise 替换严重度、文本和时间，但不取消消音。
/// 消音只表示蜂鸣器停下，不删除告警。新出现的代码会取消消音。
/// 清除不消音，也不阻止之后对同一代码再次 Raise。
/// </summary>
public sealed class AlarmService : IAlarmService
{
    private static readonly IReadOnlyList<AlarmInfo> Empty = Array.AsReadOnly(Array.Empty<AlarmInfo>());

    private readonly object _gate = new();
    private readonly IEventAggregator? _events;
    private readonly Func<DateTimeOffset> _clock;
    private readonly List<AlarmInfo> _alarms = [];
    private IReadOnlyList<AlarmInfo> _active = Empty;
    private AlarmSeverity? _highest;
    private bool _muted;
    private Action? _changed;

    public AlarmService(IEventAggregator? eventAggregator = null)
        : this(eventAggregator, static () => DateTimeOffset.UtcNow)
    {
    }

    internal AlarmService(IEventAggregator? eventAggregator, Func<DateTimeOffset> clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _events = eventAggregator;
        _clock = clock;
    }

    public IReadOnlyList<AlarmInfo> Active
    {
        get
        {
            lock (_gate)
            {
                return _active;
            }
        }
    }

    public AlarmSeverity? HighestSeverity
    {
        get
        {
            lock (_gate)
            {
                return _highest;
            }
        }
    }

    public bool IsMuted
    {
        get
        {
            lock (_gate)
            {
                return _muted;
            }
        }
    }

    public event Action? Changed
    {
        add
        {
            lock (_gate)
            {
                _changed += value;
            }
        }
        remove
        {
            lock (_gate)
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

        Dispatch(Update(() =>
        {
            Upsert(new AlarmInfo
            {
                Code = code,
                Severity = severity,
                Message = message,
                RaisedAt = _clock(),
            });
            return true;
        }));
    }

    public bool IsActive(AlarmCode code)
    {
        ThrowIfUndefined(code, nameof(code));
        lock (_gate)
        {
            return IndexOf(code) >= 0;
        }
    }

    public void Clear(AlarmCode code)
    {
        ThrowIfUndefined(code, nameof(code));
        Dispatch(Update(() =>
        {
            var index = IndexOf(code);
            if (index < 0)
            {
                return false;
            }

            _alarms.RemoveAt(index);
            RememberSnapshot();
            return true;
        }));
    }

    public void ClearAll()
    {
        Dispatch(Update(() =>
        {
            if (_alarms.Count == 0)
            {
                return false;
            }

            _alarms.Clear();
            RememberSnapshot();
            return true;
        }));
    }

    public void Mute()
    {
        Dispatch(Update(() =>
        {
            if (_muted)
            {
                return false;
            }

            _muted = true;
            return true;
        }));
    }

    private (Action? Changed, AlarmChangedEvent? Payload) Update(Func<bool> change)
    {
        lock (_gate)
        {
            if (!change())
            {
                return (null, null);
            }

            return (_changed, new AlarmChangedEvent(_active, _highest, _muted));
        }
    }

    private void Upsert(AlarmInfo alarm)
    {
        var index = IndexOf(alarm.Code);
        var isNew = index < 0;
        if (!isNew)
        {
            _alarms.RemoveAt(index);
        }

        var insertAt = _alarms.Count;
        while (insertAt > 0 && _alarms[insertAt - 1].RaisedAt > alarm.RaisedAt)
        {
            insertAt--;
        }

        _alarms.Insert(insertAt, alarm);
        if (isNew)
        {
            // 同一代码再次 Raise 只替换条目。只有新出现的代码才取消消音。
            _muted = false;
        }

        RememberSnapshot();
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

        notice.Changed?.Invoke();
        _events?.GetEvent<PubSubEvent<AlarmChangedEvent>>().Publish(notice.Payload);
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
