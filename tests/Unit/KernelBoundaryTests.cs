using System.Reflection;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;

namespace AgingTool.Tests.Unit;

public class KernelBoundaryTests
{
    [Fact]
    public void Kernel_defines_background_services_and_not_a_home_grown_module_or_event_bus()
    {
        var assembly = typeof(IBackgroundService).Assembly;
        var names = assembly.GetTypes().Select(type => type.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains(nameof(IBackgroundService), names);
        Assert.Contains(nameof(IBackgroundServiceRegistry), names);
        Assert.Contains(nameof(BackgroundServiceOrchestrator), names);
        Assert.DoesNotContain("IModule", names);
        Assert.DoesNotContain("IEventBus", names);
        Assert.DoesNotContain(
            assembly.GetReferencedAssemblies(),
            reference => reference.Name is "Microsoft.Extensions.Hosting" or "CommunityToolkit.Mvvm");
    }

    [Fact]
    public void Infrastructure_does_not_reference_hosting_or_community_toolkit()
    {
        var assembly = typeof(AppPaths).Assembly;
        Assert.DoesNotContain(
            assembly.GetReferencedAssemblies(),
            reference => reference.Name is "Microsoft.Extensions.Hosting" or "CommunityToolkit.Mvvm");
    }
}
