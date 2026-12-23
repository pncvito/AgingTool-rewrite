using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.ViewModels;

namespace AgingTool.Tests.Wpf;

public class HistoryViewTests
{
    [Fact]
    public void View_xaml_has_chinese_filters_report_export_and_history_columns()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "HistoryView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"开始日期\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"结束日期\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"操作员\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"查询\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"全部\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"生成当天报表\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"导出 CSV\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"开始时间\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"结束时间\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"时长\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"模式/循环\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"结果\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"告警/精度\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"线体/工站\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Brush.Failure", xaml, StringComparison.Ordinal);
        Assert.Contains("Success", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MultiDataTrigger", xaml, StringComparison.Ordinal);
        Assert.Contains("Path=IsSelected", xaml, StringComparison.Ordinal);
        Assert.Contains("Language=\"zh-CN\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("历史记录页将在后续任务实现。", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_uses_prism_bindable_base_delegate_commands_and_default_days()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "HistoryViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("DefaultDays = 30", source, StringComparison.Ordinal);
        Assert.Contains("DisplayLimit = 200", source, StringComparison.Ordinal);
        Assert.Contains("CsvField.Escape", source, StringComparison.Ordinal);
        Assert.Contains("CsvField.Utf8Bom", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.Equal("HistoryView", ViewNames.History);
        Assert.Equal(30, HistoryViewModel.DefaultDays);
        Assert.Equal(200, HistoryViewModel.DisplayLimit);
    }

    [Fact]
    public void Shell_registers_history_for_content_region_navigation()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("RegisterForNavigation<HistoryView, HistoryViewModel>(ViewNames.History)", registration, StringComparison.Ordinal);

        var catalog = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "NavigationCatalog.cs"));
        Assert.Contains("ViewNames.History", catalog, StringComparison.Ordinal);
        Assert.Contains("历史记录", catalog, StringComparison.Ordinal);

        var services = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppServiceRegistration.cs"));
        Assert.Contains("RegisterSingleton<IFileSaveDialog, WpfFileSaveDialog>", services, StringComparison.Ordinal);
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
