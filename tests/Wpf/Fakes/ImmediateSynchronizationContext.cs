namespace AgingTool.Tests.Wpf.Fakes;

/// <summary>
/// Runs posted callbacks inline so Prism <c>ThreadOption.UIThread</c> subscriptions
/// deliver during tests that have no WPF dispatcher.
/// </summary>
internal sealed class ImmediateSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => d(state);

    public override void Send(SendOrPostCallback d, object? state) => d(state);
}
