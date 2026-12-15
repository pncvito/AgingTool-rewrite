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

/// <summary>
/// 启动时删除过期精度明细，再补记 <c>EndTime</c> 为空的运行。
/// <see cref="RefreshEndDayReport"/> 留给 T11/T12 接到 <c>IBurnInReportService.GenerateAsync</c>。
/// 未设置时启动只改历史，不生成报表。运行事件订阅不在这里。
/// </summary>
public sealed class HistoryRecorder : IBackgroundService
{
    private readonly IHistoryService _history;

    public HistoryRecorder(IHistoryService history)
    {
        ArgumentNullException.ThrowIfNull(history);
        _history = history;
    }

    /// <summary>
    /// 补记写出的每个结束日调用一次。T11/T12 接到报表服务后再赋值。
    /// 默认不调用，启动不会重生成日报表。
    /// </summary>
    public EndDayReportRefresh? RefreshEndDayReport { get; set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _history.DeleteExpiredAccuracy();
        await _history.RecoverInterruptedAsync(RefreshEndDayReport, cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
