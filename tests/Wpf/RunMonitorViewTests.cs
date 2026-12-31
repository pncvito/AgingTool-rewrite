using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.ViewModels;

namespace AgingTool.Tests.Wpf;

public class RunMonitorViewTests
{
    [Fact]
    public void View_xaml_has_start_stop_home_and_no_pause_or_software_estop()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "RunMonitorView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"开始老化\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"停止老化\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"老化轴回零\"", xaml, StringComparison.Ordinal);
        Assert.Contains("运行日志（最近 1000 行）", xaml, StringComparison.Ordinal);
        Assert.Contains("老化轴坐标", xaml, StringComparison.Ordinal);
        Assert.Contains("线体 / 工站", xaml, StringComparison.Ordinal);
        Assert.Contains("试运行 DryRun", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Loaded=\"OnLoaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Unloaded=\"OnUnloaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("LineStationBox", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("暂停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("急停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Pause", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EStop", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EmergencyStop", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_uses_prism_navigation_and_ui_thread_events()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "RunMonitorViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("ThreadOption.UIThread", source, StringComparison.Ordinal);
        Assert.Contains("keepSubscriberReferenceAlive: true", source, StringComparison.Ordinal);
        Assert.Contains("OnNavigatedTo", source, StringComparison.Ordinal);
        Assert.Contains("OnNavigatedFrom", source, StringComparison.Ordinal);
        Assert.Contains("LogLimit = AgingLimits.RunLogUiLimit", source, StringComparison.Ordinal);
        Assert.Contains("BeginInvoke", source, StringComparison.Ordinal);
        Assert.DoesNotContain("dispatcher.Invoke(action)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PauseAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AbortAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EmergencyStopAllAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.Equal("RunMonitorView", ViewNames.Monitor);
        Assert.Equal(1000, RunMonitorViewModel.LogLimit);
    }

    [Fact]
    public void Shell_registers_run_monitor_for_content_region_navigation()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("RegisterForNavigation<RunMonitorView, RunMonitorViewModel>(ViewNames.Monitor)", registration, StringComparison.Ordinal);
        Assert.DoesNotContain("MonitorView, MonitorViewModel", registration, StringComparison.Ordinal);

        var catalog = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "NavigationCatalog.cs"));
        Assert.Contains("ViewNames.Monitor", catalog, StringComparison.Ordinal);
        Assert.Contains("运行监控", catalog, StringComparison.Ordinal);

        var services = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppServiceRegistration.cs"));
        Assert.Contains("IBurnInConfigDirtyState", services, StringComparison.Ordinal);
        Assert.Contains("ICoordinateRefreshTimer", services, StringComparison.Ordinal);
        var shell = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("MonitorCoordinateRefreshInterval", shell, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromMilliseconds(500), AgingTool.Shared.Contracts.Motion.MotionLimits.MonitorCoordinateRefreshInterval);

        var navigator = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "PrismRegionNavigator.cs"));
        Assert.Contains("OnNavigatedFrom", navigator, StringComparison.Ordinal);
        Assert.Contains("Dispose()", navigator, StringComparison.Ordinal);
        Assert.Contains("DataContext", navigator, StringComparison.Ordinal);
        Assert.Contains("RemoveAll()", navigator, StringComparison.Ordinal);

        var viewCode = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "RunMonitorView.xaml.cs"));
        Assert.Contains("UpdateSource()", viewCode, StringComparison.Ordinal);
        Assert.Contains("OnViewUnloaded", viewCode, StringComparison.Ordinal);
        Assert.Contains("OnViewLoaded", viewCode, StringComparison.Ordinal);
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
