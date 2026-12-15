using AgingTool.Shared.Contracts;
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

/// <summary>操作日志写队列的后台服务占位。启动阶段第一个启动，停止时再刷盘。</summary>
public sealed class AuditWriteQueue : IBackgroundService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>组合根占位。审计读写在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class OperationLog : IOperationLog
{
    public void Record(OperationLogWrite entry) => throw Pending();

    public AuditQueryResult Query(AuditQuery query) => throw Pending();

    public Task<OperationResult> ExportCsvAsync(
        AuditQuery query,
        string filePath,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public AuditIntegrity Verify(DateOnly day) => throw Pending();

    public Task FlushAsync(CancellationToken cancellationToken = default) => throw Pending();

    private static NotImplementedException Pending() => new("IOperationLog 的业务实现尚未接入。");
}
