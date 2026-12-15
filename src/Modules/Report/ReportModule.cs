using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Report;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Report;

public sealed class ReportModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IBurnInReportService, BurnInReportService>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}

/// <summary>组合根占位。报表生成在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class BurnInReportService : IBurnInReportService
{
    public string LineStation => throw Pending();

    public Task<OperationResult> SaveLineStationAsync(
        string lineStation,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task GenerateAsync(DateOnly day, CancellationToken cancellationToken = default) => throw Pending();

    private static NotImplementedException Pending() => new("IBurnInReportService 的业务实现尚未接入。");
}
