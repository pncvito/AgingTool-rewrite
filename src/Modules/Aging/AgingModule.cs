using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Aging;

public sealed class AgingModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAgingEngine>(provider =>
            new AgingEngine(
                provider.Resolve<IBurnInConfigStore>(),
                provider.Resolve<IBurnInConfigValidator>(),
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IAxisTravelStore>(),
                provider.Resolve<IAlarmService>(),
                provider.Resolve<IAuthService>(),
                provider.Resolve<IEventAggregator>(),
                TimeProvider.System,
                board: provider.Resolve<IBoardOperationGate>()));
        containerRegistry.RegisterSingleton<TowerLightService>(provider =>
            new TowerLightService(
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IAlarmService>(),
                provider.Resolve<IAgingEngine>()));
        containerRegistry.RegisterSingleton<SafetyMonitor>(provider =>
            new SafetyMonitor(
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IAgingEngine>(),
                provider.Resolve<IAlarmService>(),
                provider.Resolve<TowerLightService>()));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        containerProvider.Resolve<IBackgroundServiceRegistry>()
            .Register(containerProvider.Resolve<SafetyMonitor>());
    }
}
