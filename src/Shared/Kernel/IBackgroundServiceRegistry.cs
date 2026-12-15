namespace AgingTool.Shared.Kernel;

/// <summary>
/// Ordered registration list for background services. Start order is registration order.
/// </summary>
public interface IBackgroundServiceRegistry
{
    void Register(IBackgroundService service);

    IReadOnlyList<IBackgroundService> Services { get; }
}
