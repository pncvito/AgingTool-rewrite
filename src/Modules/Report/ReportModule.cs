using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Report;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Report;

public sealed class ReportModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        // 保存线体时才读引擎状态。占位实现抛出 NotImplementedException 时，视为当前没有在老化。
        // Report 先于 Aging 初始化，不能在构造函数里互解析。
        containerRegistry.RegisterSingleton<IBurnInReportService>(provider =>
            new BurnInReportService(
                AppContext.BaseDirectory,
                provider.Resolve<IHistoryService>(),
                () => provider.Resolve<IAgingEngine>().State,
                TimeProvider.System));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
