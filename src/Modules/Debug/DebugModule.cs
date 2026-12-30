using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Debug;

public sealed class DebugModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IDebugService>(provider =>
            new DebugService(
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IAgingEngine>(),
                provider.Resolve<IAlarmService>(),
                provider.Resolve<IAxisTravelStore>(),
                provider.Resolve<IOperationLog>(),
                provider.Resolve<IAuthService>(),
                provider.Resolve<IBurnInConfigStore>(),
                board: provider.Resolve<IBoardOperationGate>()));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
