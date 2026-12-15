using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Kernel;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.History;

public sealed class HistoryModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IHistoryService, HistoryService>();
        containerRegistry.RegisterSingleton<HistoryRecorder>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
        containerProvider.Resolve<IBackgroundServiceRegistry>()
            .Register(containerProvider.Resolve<HistoryRecorder>());
    }
}

/// <summary>历史补记与订阅的后台服务占位。排在审计写队列之后启动。</summary>
public sealed class HistoryRecorder : IBackgroundService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>组合根占位。历史读写在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class HistoryService : IHistoryService
{
    public Task RecordSessionAsync(AgingSessionRecord session, CancellationToken cancellationToken = default) =>
        throw Pending();

    public IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query) => throw Pending();

    public IReadOnlyList<AccuracyRecord>? GetAccuracy(string runId) => throw Pending();

    private static NotImplementedException Pending() => new("IHistoryService 的业务实现尚未接入。");
}
