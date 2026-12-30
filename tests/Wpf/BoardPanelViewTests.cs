using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf;

public class BoardPanelViewTests
{
    [Fact]
    public void View_xaml_has_reconnect_reset_and_no_pause_or_software_estop()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "BoardPanelView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"重新连接\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"复位板卡\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Command=\"{Binding ReconnectCommand}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Command=\"{Binding ResetCommand}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("配置目录", xaml, StringComparison.Ordinal);
        Assert.Contains("安全选项", xaml, StringComparison.Ordinal);
        Assert.Contains("Loaded=\"OnLoaded\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Unloaded=\"OnUnloaded\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("暂停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("急停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_and_startup_use_begin_invoke_and_cancel_on_exit()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "BoardPanelViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("BeginInvoke", source, StringComparison.Ordinal);
        Assert.Contains("IDisposable", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);

        var app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "App.xaml.cs"));
        Assert.Contains("ConnectOnStartupAsync", app, StringComparison.Ordinal);
        Assert.Contains("WaitForShutdownCleanup", app, StringComparison.Ordinal);
        Assert.Contains("ShutdownCleanup", app, StringComparison.Ordinal);
        var cleanup = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "ShutdownCleanup.cs"));
        Assert.Contains("CancelAndWaitResetAsync", cleanup, StringComparison.Ordinal);
        Assert.Contains("CancelAndWaitConnectAsync", cleanup, StringComparison.Ordinal);
        Assert.Contains("CancelAndWaitMotionJobAsync", cleanup, StringComparison.Ordinal);
        Assert.Contains("EmergencyStopAllAsync", cleanup, StringComparison.Ordinal);
        Assert.Contains("DisconnectAsync", cleanup, StringComparison.Ordinal);
        Assert.Contains("PreventAgingStartOnExit", cleanup, StringComparison.Ordinal);

        var leadshine = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Modules", "Motion", "LeadshineMotionAdapter.cs"));
        Assert.Contains("CompareExchange(ref _resetCts, linked, null)", leadshine, StringComparison.Ordinal);
        Assert.DoesNotContain("previous?.Dispose()", leadshine, StringComparison.Ordinal);

        Assert.Equal("BoardPanelView", ViewNames.BoardPanel);
        Assert.Equal("未连接", BoardConnectionStatus.Format(AgingTool.Shared.Contracts.Motion.MotionConnectionState.Failed, null));
        Assert.Equal(
            "已连接（安全输入缺失）",
            BoardConnectionStatus.Format(AgingTool.Shared.Contracts.Motion.MotionConnectionState.Connected, "安全输入缺失"));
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
