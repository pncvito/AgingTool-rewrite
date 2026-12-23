using AgingTool.Shared.Contracts.Alarm;
using Prism.Events;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Alarm;

public sealed class AlarmModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAlarmService>(provider =>
            new AlarmService(provider.Resolve<IEventAggregator>()));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
