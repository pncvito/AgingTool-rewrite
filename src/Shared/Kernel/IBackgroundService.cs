namespace AgingTool.Shared.Kernel;

/// <summary>
/// Process-lifetime background work started and stopped by <see cref="BackgroundServiceOrchestrator"/>.
/// Replaces a hosted service. Modules register implementations; this interface does not replace Prism.
/// </summary>
public interface IBackgroundService
{
    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
