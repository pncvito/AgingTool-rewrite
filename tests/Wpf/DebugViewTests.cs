using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Wpf;

public class DebugViewTests
{
    [Fact]
    public void View_xaml_has_four_sections_toolbar_and_no_pause_or_software_estop()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "DebugView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Loaded=\"OnLoaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Unloaded=\"OnUnloaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"停止所有电机\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"清除所有轴组故障\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"刷新\"", xaml, StringComparison.Ordinal);
        Assert.Contains("轴组", xaml, StringComparison.Ordinal);
        Assert.Contains("轴状态", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"位置\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"编码器\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"正限位\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"负限位\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"原点\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"报警\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"运行\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"回零\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"回零\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"设零\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"清除\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"使能\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"寻限位\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"Jog\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"相对\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"绝对\"", xaml, StringComparison.Ordinal);
        Assert.Contains("速度类型", xaml, StringComparison.Ordinal);
        Assert.Contains("速度值", xaml, StringComparison.Ordinal);
        Assert.Contains("控制手柄", xaml, StringComparison.Ordinal);
        Assert.Contains("气缸", xaml, StringComparison.Ordinal);
        Assert.Contains("DI 状态", xaml, StringComparison.Ordinal);
        Assert.Contains("DO 开关", xaml, StringComparison.Ordinal);
        Assert.Contains("互锁提示", xaml, StringComparison.Ordinal);
        Assert.Contains("PreviewMouseLeftButtonDown=\"OnHandlePressed\"", xaml, StringComparison.Ordinal);
        Assert.Contains("PreviewMouseLeftButtonUp=\"OnHandleReleased\"", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("暂停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("急停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Pause", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EStop", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EmergencyStop", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("手动调试页将在后续任务实现", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_uses_prism_navigation_begin_invoke_and_debug_service()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "DebugViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand<DebugAxisRowViewModel>", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("IDisposable", source, StringComparison.Ordinal);
        Assert.Contains("OnNavigatedTo", source, StringComparison.Ordinal);
        Assert.Contains("OnNavigatedFrom", source, StringComparison.Ordinal);
        Assert.Contains("IDebugService", source, StringComparison.Ordinal);
        Assert.Contains("CheckSoftTravel", source, StringComparison.Ordinal);
        Assert.Contains("Permission.ManualDebug", source, StringComparison.Ordinal);
        Assert.Contains("BeginInvoke", source, StringComparison.Ordinal);
        Assert.Contains("FindAxisTravelAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("dispatcher.Invoke(action)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IDialogService", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EmergencyStopAllAsync", source, StringComparison.Ordinal);
        Assert.Equal("DebugView", ViewNames.Debug);
        Assert.Equal(TimeSpan.FromMilliseconds(200), MotionLimits.DebugPollInterval);
    }

    [Fact]
    public void Shell_registers_debug_page_and_placeholder_is_gone()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("RegisterForNavigation<DebugView, DebugViewModel>(ViewNames.Debug)", registration, StringComparison.Ordinal);

        Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "PageViewModels.cs")));
        Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "PlaceholderPageViewModel.cs")));
        var registrationSource = registration;
        Assert.Contains("DebugViewModel", registrationSource, StringComparison.Ordinal);
        Assert.DoesNotContain("手动调试页将在后续任务实现", registrationSource, StringComparison.Ordinal);

        var viewCode = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "DebugView.xaml.cs"));
        Assert.Contains("OnViewLoaded", viewCode, StringComparison.Ordinal);
        Assert.Contains("OnViewUnloaded", viewCode, StringComparison.Ordinal);
        Assert.Contains("JogPressAsync", viewCode, StringComparison.Ordinal);
        Assert.Contains("JogReleaseAsync", viewCode, StringComparison.Ordinal);

        var timer = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "DispatcherCoordinateRefreshTimer.cs"));
        Assert.Contains("DebugPollInterval", timer, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromMilliseconds(200), AgingTool.Shared.Contracts.Motion.MotionLimits.DebugPollInterval);
        var shell = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("DebugPollInterval", shell, StringComparison.Ordinal);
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
