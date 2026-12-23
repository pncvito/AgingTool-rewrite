using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Audit;

public sealed class AuditModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IOperationLog, OperationLog>();
        containerRegistry.RegisterSingleton<AuditWriteQueue>();
        containerRegistry.RegisterSingleton<AuditGlue>(provider =>
            new AuditGlue(
                provider.Resolve<IEventAggregator>(),
                provider.Resolve<IOperationLog>(),
                provider.Resolve<IAlarmService>()));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        var registry = containerProvider.Resolve<IBackgroundServiceRegistry>();
        registry.Register(containerProvider.Resolve<AuditWriteQueue>());
        registry.Register(containerProvider.Resolve<AuditGlue>());
    }
}
