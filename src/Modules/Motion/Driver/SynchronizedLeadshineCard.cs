namespace AgingTool.Modules.Motion;

/// <summary>
/// 只把单次同步驱动调用串行化。轮询、延时和等待不得持有这把锁。
/// </summary>
internal sealed class SynchronizedLeadshineCard
{
    private readonly ILeadshineDriver _driver;
    private readonly object _gate = new();
    private int _active;
    private int _maxConcurrent;

    public SynchronizedLeadshineCard(ILeadshineDriver driver)
    {
        _driver = driver;
    }

    public LeadshineCardKind Kind => _driver.Kind;

    public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

    public T Call<T>(Func<ILeadshineDriver, T> body)
    {
        lock (_gate)
        {
            var now = Interlocked.Increment(ref _active);
            try
            {
                UpdateMax(now);
                return body(_driver);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }

    public void Call(Action<ILeadshineDriver> body) =>
        Call(driver =>
        {
            body(driver);
            return 0;
        });

    private void UpdateMax(int now)
    {
        int snapshot;
        do
        {
            snapshot = _maxConcurrent;
            if (now <= snapshot)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref _maxConcurrent, now, snapshot) != snapshot);
    }
}
