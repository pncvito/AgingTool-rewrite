using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Kernel;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Audit;

public sealed class AuditModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IOperationLog, OperationLog>();
        containerRegistry.RegisterSingleton<AuditWriteQueue>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        containerProvider.Resolve<IBackgroundServiceRegistry>()
            .Register(containerProvider.Resolve<AuditWriteQueue>());
    }
}
