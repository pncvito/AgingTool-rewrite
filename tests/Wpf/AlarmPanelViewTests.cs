using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.ViewModels;

namespace AgingTool.Tests.Wpf;

public class AlarmPanelViewTests
{
    [Fact]
    public void View_xaml_has_live_list_mute_clear_and_mahapps_row_style()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "AlarmPanelView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Loaded=\"OnLoaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Unloaded=\"OnUnloaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ItemsSource=\"{Binding Alarms}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Binding BadgeText", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"级别\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"代码\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"内容\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"时间\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"消音\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"清除全部告警\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Command=\"{Binding MuteCommand}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Command=\"{Binding ClearAllCommand}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("EmptyText", xaml, StringComparison.Ordinal);
        Assert.Contains("Brush.SidebarBackground", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("IsEnabled=\"False\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("暂停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("急停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Pause", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EStop", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_uses_prism_commands_begin_invoke_and_dispose()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "AlarmPanelViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("IDisposable", source, StringComparison.Ordinal);
        Assert.Contains("BeginInvoke", source, StringComparison.Ordinal);
        Assert.Contains("keepSubscriberReferenceAlive: true", source, StringComparison.Ordinal);
        Assert.Contains("IAlarmService", source, StringComparison.Ordinal);
        Assert.Contains("Mute()", source, StringComparison.Ordinal);
        Assert.Contains("ClearAll()", source, StringComparison.Ordinal);
        Assert.Contains("OnViewUnloaded", source, StringComparison.Ordinal);
        Assert.Contains("OnViewLoaded", source, StringComparison.Ordinal);
        Assert.DoesNotContain("dispatcher.Invoke(action)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PauseAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EmergencyStopAllAsync", source, StringComparison.Ordinal);

        var viewCode = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "AlarmPanelView.xaml.cs"));
        Assert.Contains("OnViewUnloaded", viewCode, StringComparison.Ordinal);
        Assert.Contains("OnViewLoaded", viewCode, StringComparison.Ordinal);

        Assert.Equal("AlarmPanelView", ViewNames.AlarmPanel);
        Assert.Equal("告警", new AlarmPanelViewModel(
            new AgingTool.Tests.Wpf.Fakes.FakeAlarmService(),
            new AgingTool.Tests.Wpf.Fakes.FakeToastService(),
            new Prism.Events.EventAggregator(),
            action => action()).Title);
    }

    [Fact]
    public void Shell_registers_alarm_panel_with_dispatch_and_alarm_service()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("RegisterForNavigation<AlarmPanelView, AlarmPanelViewModel>(ViewNames.AlarmPanel)", registration, StringComparison.Ordinal);
        Assert.Contains("AlarmPanelViewModel.DispatchToUi", registration, StringComparison.Ordinal);
        Assert.Contains("IAlarmService", registration, StringComparison.Ordinal);
        Assert.Contains("IEventAggregator", registration, StringComparison.Ordinal);

        var services = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppServiceRegistration.cs"));
        Assert.DoesNotContain("RegisterSingleton<AlarmPanelViewModel>", services, StringComparison.Ordinal);

        var loader = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "ShellRegionLoader.cs"));
        Assert.Contains("RegionNames.AlarmPanelRegion", loader, StringComparison.Ordinal);
        Assert.Contains("ViewNames.AlarmPanel", loader, StringComparison.Ordinal);

        var main = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "MainWindow.xaml"));
        Assert.Contains("AlarmPanelRegion", main, StringComparison.Ordinal);
        Assert.DoesNotContain("暂停", main, StringComparison.Ordinal);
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
