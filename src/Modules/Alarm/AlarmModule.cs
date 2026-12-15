using AgingTool.Shared.Contracts.Alarm;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Alarm;

public sealed class AlarmModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAlarmService, AlarmService>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
