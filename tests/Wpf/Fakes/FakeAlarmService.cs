using AgingTool.Shared.Contracts.Alarm;

namespace AgingTool.Tests.Wpf.Fakes;

/// <summary>In-memory alarm service for sidebar tests. Semantics match <c>IAlarmService</c>.</summary>
internal sealed class FakeAlarmService : IAlarmService
{
    private readonly List<AlarmInfo> _alarms = [];
    private IReadOnlyList<AlarmInfo> _active = Array.AsReadOnly(Array.Empty<AlarmInfo>());
    private AlarmSeverity? _highest;
    private bool _muted;
    private readonly Func<DateTimeOffset> _clock;

    public FakeAlarmService(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<AlarmInfo> Active => _active;

    public AlarmSeverity? HighestSeverity => _highest;

    public bool IsMuted => _muted;

    public int MuteCalls { get; private set; }

    public int ClearAllCalls { get; private set; }

    public event Action? Changed;

    public Exception? MuteException { get; set; }

    public Exception? ClearAllException { get; set; }

    public void Raise(AlarmCode code, AlarmSeverity severity, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var index = IndexOf(code);
        if (index >= 0)
        {
            var current = _alarms[index];
            if (severity < current.Severity ||
                (severity == current.Severity && message == current.Message))
            {
                return;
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
            Changed?.Invoke();
            return;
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
        Changed?.Invoke();
    }

    public bool IsActive(AlarmCode code) => IndexOf(code) >= 0;

    public void Clear(AlarmCode code)
    {
        var index = IndexOf(code);
        if (index < 0)
        {
            return;
        }

        _alarms.RemoveAt(index);
        if (_alarms.Count == 0)
        {
            _muted = false;
        }

        RememberSnapshot();
        Changed?.Invoke();
    }

    public void ClearAll()
    {
        ClearAllCalls++;
        if (ClearAllException is not null)
        {
            throw ClearAllException;
        }

        if (_alarms.Count == 0)
        {
            if (!_muted)
            {
                return;
            }

            _muted = false;
            Changed?.Invoke();
            return;
        }

        _alarms.Clear();
        _muted = false;
        RememberSnapshot();
        Changed?.Invoke();
    }

    public void Mute()
    {
        MuteCalls++;
        if (MuteException is not null)
        {
            throw MuteException;
        }

        if (_muted || _alarms.Count == 0)
        {
            return;
        }

        _muted = true;
        Changed?.Invoke();
    }

    public int SubscriberCount => Changed?.GetInvocationList().Length ?? 0;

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
            _active = Array.AsReadOnly(Array.Empty<AlarmInfo>());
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
}
