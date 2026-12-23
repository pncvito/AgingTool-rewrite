namespace AgingTool.App.Services;

/// <summary>
/// Process-wide mutex <c>Global\AgingTool.App</c> (SPEC FR-14, ARCH §2.6).
/// The second instance must show a prompt and exit (AC-14.1).
/// If another Windows user already holds the mutex, opening it throws
/// <see cref="UnauthorizedAccessException"/>; that is treated as already running.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    public const string MutexName = @"Global\AgingTool.App";

    public const string AlreadyRunningMessage = "AgingTool 已在运行。";

    private readonly NamedMutexFactory _mutexFactory;
    private Mutex? _mutex;
    private bool _owned;

    public SingleInstanceGuard()
        : this(CreateNamedMutex)
    {
    }

    internal SingleInstanceGuard(NamedMutexFactory mutexFactory)
    {
        _mutexFactory = mutexFactory ?? throw new ArgumentNullException(nameof(mutexFactory));
    }

    public bool IsOwner => _owned;

    public bool TryAcquire() => TryAcquire(MutexName);

    public bool TryAcquire(string mutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        ObjectDisposedException.ThrowIf(_mutex is not null, this);

        try
        {
            _mutex = _mutexFactory(initiallyOwned: true, mutexName, out var createdNew);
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
        catch (UnauthorizedAccessException)
        {
            _owned = false;
            _mutex?.Dispose();
            _mutex = null;
            return false;
        }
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

    private static Mutex CreateNamedMutex(bool initiallyOwned, string name, out bool createdNew) =>
        new(initiallyOwned, name, out createdNew);

    internal delegate Mutex NamedMutexFactory(bool initiallyOwned, string name, out bool createdNew);
}
