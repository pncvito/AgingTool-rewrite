using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class ManualCoordinateRefreshTimer : ICoordinateRefreshTimer
{
    public ManualCoordinateRefreshTimer()
        : this(TimeSpan.FromMilliseconds(200))
    {
    }

    public ManualCoordinateRefreshTimer(TimeSpan interval)
    {
        Interval = interval;
    }

    public bool IsRunning { get; private set; }

    public TimeSpan Interval { get; }

    public int StartCalls { get; private set; }

    public int StopCalls { get; private set; }

    public event EventHandler? Tick;

    public void Start()
    {
        StartCalls++;
        IsRunning = true;
    }

    public void Stop()
    {
        StopCalls++;
        IsRunning = false;
    }

    public void Pulse()
    {
        if (IsRunning)
        {
            Tick?.Invoke(this, EventArgs.Empty);
        }
    }
}
