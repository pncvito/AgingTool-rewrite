using AgingTool.Shared.Contracts.Auth;
using Prism.Events;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Auth;

public sealed class AuthModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAuthService>(provider =>
            new AuthService(
                AppContext.BaseDirectory,
                TimeProvider.System,
                operationLog: null,
                events: provider.Resolve<IEventAggregator>()));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
