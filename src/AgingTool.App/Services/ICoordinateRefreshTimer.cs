namespace AgingTool.App.Services;

/// <summary>
/// Repeating timer used by the run-monitor coordinate table.
/// Production uses <see cref="DispatcherCoordinateRefreshTimer"/>; tests inject a manual clock.
/// </summary>
public interface ICoordinateRefreshTimer
{
    bool IsRunning { get; }

    event EventHandler? Tick;

    void Start();

    void Stop();
}
