namespace AgingTool.Modules.Aging;

/// <summary>
/// 连续 <paramref name="required"/> 次读到同一新值后才翻转。
/// 急停用 1，其它信号用 <see cref="Shared.Contracts.Safety.SafetyLimits.DebounceCount"/>。
/// </summary>
internal sealed class DebouncedSignal
{
    private readonly int _required;
    private bool _candidate;
    private int _streak;

    public DebouncedSignal(int required)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(required, 1);
        _required = required;
    }

    public bool Stable { get; private set; }

    public bool Previous { get; private set; }

    public bool Rose => Stable && !Previous;

    public bool Update(bool raw)
    {
        Previous = Stable;
        if (raw == Stable)
        {
            _candidate = raw;
            _streak = 0;
            return false;
        }

        if (raw != _candidate)
        {
            _candidate = raw;
            _streak = 1;
        }
        else
        {
            _streak++;
        }

        if (_streak < _required)
        {
            return false;
        }

        Stable = raw;
        _streak = 0;
        return true;
    }

    public void Reset()
    {
        Stable = false;
        Previous = false;
        _candidate = false;
        _streak = 0;
    }
}
