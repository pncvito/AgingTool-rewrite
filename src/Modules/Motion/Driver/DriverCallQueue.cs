namespace AgingTool.Modules.Motion;

/// <summary>单队列串行化全部驱动调用，避免板卡竞态（SPEC §8.4）。</summary>
internal sealed class DriverCallQueue
{
    private readonly SemaphoreSlim _serial = new(1, 1);
    private int _active;
    private int _maxConcurrent;

    public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

    public T Invoke<T>(Func<T> body)
    {
        _serial.Wait();
        var now = Interlocked.Increment(ref _active);
        try
        {
            UpdateMax(now);
            return body();
        }
        finally
        {
            Interlocked.Decrement(ref _active);
            _serial.Release();
        }
    }

    public void Invoke(Action body) =>
        Invoke(() =>
        {
            body();
            return 0;
        });

    public async Task<T> InvokeAsync<T>(Func<Task<T>> body, CancellationToken cancellationToken)
    {
        await _serial.WaitAsync(cancellationToken).ConfigureAwait(false);
        var now = Interlocked.Increment(ref _active);
        try
        {
            UpdateMax(now);
            return await body().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
            _serial.Release();
        }
    }

    public Task InvokeAsync(Func<Task> body, CancellationToken cancellationToken) =>
        InvokeAsync(async () =>
        {
            await body().ConfigureAwait(false);
            return 0;
        }, cancellationToken);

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
