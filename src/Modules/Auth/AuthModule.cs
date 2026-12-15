using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Auth;

public sealed class AuthModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAuthService>(provider =>
            new AuthService(AppContext.BaseDirectory, TimeProvider.System, provider.Resolve<IOperationLog>()));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
