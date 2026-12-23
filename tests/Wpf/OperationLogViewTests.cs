using System.IO;
using AgingTool.App.Navigation;

namespace AgingTool.Tests.Wpf;

public class OperationLogViewTests
{
    [Fact]
    public void View_xaml_has_chinese_filters_integrity_banner_and_export()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "OperationLogView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("操作日志完整性校验失败", xaml, StringComparison.Ordinal);
        Assert.Contains("ShowIntegrityWarning", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"日期\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"用户\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"类别\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"关键字\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"查询\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"导出 CSV\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"时间\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"结果\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Brush.Failure", xaml, StringComparison.Ordinal);
        Assert.Contains("Success", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MultiDataTrigger", xaml, StringComparison.Ordinal);
        Assert.Contains("Path=IsSelected", xaml, StringComparison.Ordinal);
        Assert.Contains("Language=\"zh-CN\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_uses_prism_bindable_base_and_delegate_commands()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "OperationLogViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("DisplayLimit = 1000", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.Equal("OperationLogView", ViewNames.OperationLog);
    }

    [Fact]
    public void Shell_registers_operation_log_for_content_region_navigation()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("RegisterForNavigation<OperationLogView, OperationLogViewModel>(ViewNames.OperationLog)", registration, StringComparison.Ordinal);

        var catalog = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "NavigationCatalog.cs"));
        Assert.Contains("ViewNames.OperationLog", catalog, StringComparison.Ordinal);
        Assert.Contains("操作日志", catalog, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgingTool.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("找不到 AgingTool.slnx。");
    }
}
