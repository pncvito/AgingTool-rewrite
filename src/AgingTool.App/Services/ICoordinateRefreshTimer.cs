namespace AgingTool.App.Services;

/// <summary>
/// Repeating timer used by the run-monitor coordinate table and the debug page.
/// Production uses <see cref="DispatcherCoordinateRefreshTimer"/>; tests inject a manual clock.
/// </summary>
public interface ICoordinateRefreshTimer
{
    bool IsRunning { get; }

    TimeSpan Interval { get; }

    event EventHandler? Tick;

    void Start();

    void Stop();
}
