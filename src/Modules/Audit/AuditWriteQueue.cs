using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Kernel;

namespace AgingTool.Modules.Audit;

/// <summary>
/// 操作日志写队列。随 <see cref="BackgroundServiceOrchestrator"/> 启停，停止时把已经入队的记录写完。
/// </summary>
public sealed class AuditWriteQueue : IBackgroundService
{
    private readonly OperationLog _log;

    public AuditWriteQueue(IOperationLog operationLog)
    {
        ArgumentNullException.ThrowIfNull(operationLog);
        _log = operationLog as OperationLog
            ?? throw new InvalidOperationException("操作日志写队列需要 OperationLog。");
    }

    public Task StartAsync(CancellationToken cancellationToken) => _log.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => _log.StopAsync(cancellationToken);
}
