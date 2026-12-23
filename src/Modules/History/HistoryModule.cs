using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.History;

public sealed class HistoryModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IHistoryService, HistoryService>();
        containerRegistry.RegisterSingleton<HistoryRecorder>(provider =>
            new HistoryRecorder(
                provider.Resolve<IHistoryService>(),
                provider.Resolve<IEventAggregator>(),
                provider));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        containerProvider.Resolve<IBackgroundServiceRegistry>()
            .Register(containerProvider.Resolve<HistoryRecorder>());
    }
}
