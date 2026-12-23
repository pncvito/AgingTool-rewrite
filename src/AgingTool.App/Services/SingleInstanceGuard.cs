namespace AgingTool.App.Services;

/// <summary>
/// Process-wide mutex <c>Global\AgingTool.App</c> (SPEC FR-14, ARCH §2.6).
/// The second instance must show a prompt and exit (AC-14.1).
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    public const string MutexName = @"Global\AgingTool.App";

    public const string AlreadyRunningMessage = "AgingTool 已在运行。";

    private Mutex? _mutex;
    private bool _owned;

    public bool IsOwner => _owned;

    public bool TryAcquire() => TryAcquire(MutexName);

    public bool TryAcquire(string mutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        ObjectDisposedException.ThrowIf(_mutex is not null, this);

        _mutex = new Mutex(initiallyOwned: true, name: mutexName, createdNew: out var createdNew);
        if (createdNew)
        {
            _owned = true;
            return true;
        }

        try
        {
            _owned = _mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            _owned = true;
        }

        return _owned;
    }

    public void Dispose()
    {
        if (_mutex is null)
        {
            return;
        }

        if (_owned)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Mutex was not owned on this thread; still dispose the handle.
            }

            _owned = false;
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
