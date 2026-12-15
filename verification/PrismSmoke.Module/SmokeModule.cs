using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Verification.PrismSmoke.Module;

/// <summary>
/// Minimal Prism 8 module used only to prove a net10.0 library can reference Prism.Core 8.1.97
/// and that PrismApplication loads an IModule. Not product code.
/// </summary>
public sealed class SmokeModule : IModule
{
    public static bool Initialized { get; private set; }

    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<SmokeMarker>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        _ = containerProvider.Resolve<SmokeMarker>();
        Initialized = true;
    }
}

public sealed class SmokeMarker
{
}
