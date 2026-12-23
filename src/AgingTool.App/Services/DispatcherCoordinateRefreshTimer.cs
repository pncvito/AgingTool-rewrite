using System.Windows.Threading;

namespace AgingTool.App.Services;

/// <summary>UI-thread coordinate poller. Interval matches the debug-page 0.2 s refresh.</summary>
public sealed class DispatcherCoordinateRefreshTimer : ICoordinateRefreshTimer
{
    private readonly DispatcherTimer _timer;

    public DispatcherCoordinateRefreshTimer()
        : this(TimeSpan.FromMilliseconds(200))
    {
    }

    public DispatcherCoordinateRefreshTimer(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "坐标刷新间隔必须为正。");
        }

        _timer = new DispatcherTimer { Interval = interval };
        _timer.Tick += OnTick;
    }

    public bool IsRunning => _timer.IsEnabled;

    public event EventHandler? Tick;

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    private void OnTick(object? sender, EventArgs e) => Tick?.Invoke(this, e);
}
