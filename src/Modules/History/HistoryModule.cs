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
/// 启动时清理过期精度明细，再把未结束运行补记为中断。
/// 设置 <see cref="RefreshEndDayReport"/> 后，每个新的结束日重生成一次日报表。
/// 运行事件订阅不在这里。
/// </summary>
public sealed class HistoryRecorder : IBackgroundService
{
    private readonly IHistoryService _history;

    public HistoryRecorder(IHistoryService history)
    {
        ArgumentNullException.ThrowIfNull(history);
        _history = history;
    }

    /// <summary>补记写出的每个结束日调用一次。未设置时只改历史。</summary>
    public EndDayReportRefresh? RefreshEndDayReport { get; set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _history.DeleteExpiredAccuracy();
        await _history.RecoverInterruptedAsync(RefreshEndDayReport, cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
