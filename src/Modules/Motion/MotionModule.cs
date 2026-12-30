using AgingTool.Shared.Contracts.Motion;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Motion;

public sealed class MotionModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton(
            typeof(IMotionAdapter),
            static _ => MotionAdapterFactory.Create(AppContext.BaseDirectory));
        containerRegistry.RegisterSingleton<IAxisTravelStore, AxisTravelStore>();
        containerRegistry.RegisterSingleton<IBoardOperationGate, BoardOperationGate>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
