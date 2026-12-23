namespace AgingTool.App.Services;

/// <summary>
/// In-memory toast queue. Newest items stay; overflow drops the oldest.
/// Lifetime is driven by <see cref="TimeProvider"/> so tests can expire items without a dispatcher.
/// </summary>
public sealed class ToastService : IToastService
{
    public const int MaxVisible = 5;

    public static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(4);

    private readonly TimeProvider _clock;
    private readonly TimeSpan _duration;
    private readonly List<ToastItem> _items = [];
    private readonly object _gate = new();

    public ToastService()
        : this(TimeProvider.System, DefaultDuration)
    {
    }

    public ToastService(TimeProvider clock, TimeSpan? duration = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _duration = duration ?? DefaultDuration;
        if (_duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "Toast 显示时长必须为正。");
        }
    }

    public IReadOnlyList<ToastItem> Visible
    {
        get
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    public event Action? Changed;

    public void Show(string message, ToastKind kind = ToastKind.Info)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        lock (_gate)
        {
            var item = new ToastItem(Guid.NewGuid(), message.Trim(), kind, _clock.GetUtcNow() + _duration);
            _items.Add(item);
            while (_items.Count > MaxVisible)
            {
                _items.RemoveAt(0);
            }
        }

        Changed?.Invoke();
    }

    public void Dismiss(Guid id)
    {
        var removed = false;
        lock (_gate)
        {
            removed = _items.RemoveAll(item => item.Id == id) > 0;
        }

        if (removed)
        {
            Changed?.Invoke();
        }
    }

    public void Tick()
    {
        var now = _clock.GetUtcNow();
        var removed = false;
        lock (_gate)
        {
            removed = _items.RemoveAll(item => item.ExpiresAt <= now) > 0;
        }

        if (removed)
        {
            Changed?.Invoke();
        }
    }
}
