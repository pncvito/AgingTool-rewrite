using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Kernel;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Aging;

public sealed class AgingModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAgingEngine, AgingEngine>();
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

/// <summary>组合根占位。老化状态机在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class AgingEngine : IAgingEngine
{
    public AgingEngineState State => throw Pending();

    public string? ActiveRunId => throw Pending();

    public AgingRunData Current => throw Pending();

#pragma warning disable CS0067
    public event Action<AgingEngineState>? StateChanged;

    public event Action<AgingRunData>? ProgressUpdated;

    public event Action<RunEvent>? RunLog;
#pragma warning restore CS0067

    public Task<OperationResult> StartAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> PauseAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> ResumeAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> StopAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default) => throw Pending();

    private static NotImplementedException Pending() => new("IAgingEngine 的业务实现尚未接入。");
}
