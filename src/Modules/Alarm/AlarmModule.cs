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

/// <summary>组合根占位。告警行为在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class AlarmService : IAlarmService
{
    public IReadOnlyList<AlarmInfo> Active => throw Pending();

    public AlarmSeverity? HighestSeverity => throw Pending();

    public bool IsMuted => throw Pending();

#pragma warning disable CS0067
    public event Action? Changed;
#pragma warning restore CS0067

    public void Raise(AlarmCode code, AlarmSeverity severity, string message) => throw Pending();

    public bool IsActive(AlarmCode code) => throw Pending();

    public void Clear(AlarmCode code) => throw Pending();

    public void ClearAll() => throw Pending();

    public void Mute() => throw Pending();

    private static NotImplementedException Pending() => new("IAlarmService 的业务实现尚未接入。");
}
