using System.IO;
using AgingTool.App;
using AgingTool.App.Composition;
using AgingTool.App.Navigation;
using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf;

public class SingleInstanceAndShellRegistrationTests
{
    [Fact]
    public void Mutex_name_matches_spec()
    {
        Assert.Equal(@"Global\AgingTool.App", SingleInstanceGuard.MutexName);
        Assert.Equal("AgingTool 已在运行。", SingleInstanceGuard.AlreadyRunningMessage);
    }

    [Fact]
    public void Second_guard_on_another_thread_cannot_acquire_the_same_mutex()
    {
        var name = "AgingTool.Test." + Guid.NewGuid().ToString("N");
        using var first = new SingleInstanceGuard();
        Assert.True(first.TryAcquire(name));
        Assert.True(first.IsOwner);

        bool? secondAcquired = null;
        var thread = new Thread(() =>
        {
            using var second = new SingleInstanceGuard();
            secondAcquired = second.TryAcquire(name);
        });
        thread.Start();
        thread.Join();

        Assert.False(secondAcquired);
    }

    [Fact]
    public void Released_mutex_can_be_acquired_again()
    {
        var name = "AgingTool.Test." + Guid.NewGuid().ToString("N");
        var first = new SingleInstanceGuard();
        Assert.True(first.TryAcquire(name));
        first.Dispose();

        using var second = new SingleInstanceGuard();
        Assert.True(second.TryAcquire(name));
    }

    [Fact]
    public void Production_mutex_name_can_be_created_or_rejected_cleanly()
    {
        using var guard = new SingleInstanceGuard();
        try
        {
            var acquired = guard.TryAcquire(SingleInstanceGuard.MutexName);
            Assert.True(acquired || !guard.IsOwner);
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or System.IO.IOException)
        {
            // Linux agents may not support the Global\ prefix; the unique-name tests still cover the guard.
            Assert.False(OperatingSystem.IsWindows());
        }
    }

    [Fact]
    public void Unauthorized_access_is_treated_as_already_running()
    {
        var guard = new SingleInstanceGuard((_, _, out createdNew) =>
        {
            createdNew = false;
            throw new UnauthorizedAccessException("Global mutex is owned by another user.");
        });

        Assert.False(guard.TryAcquire(SingleInstanceGuard.MutexName));
        Assert.False(guard.IsOwner);
        guard.Dispose();
    }

    [Fact]
    public void App_startup_checks_the_mutex_before_prism_initialization()
    {
        var app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "App.xaml.cs"));
        var mutexIndex = app.IndexOf("TryAcquire", StringComparison.Ordinal);
        var baseStartup = app.IndexOf("base.OnStartup", StringComparison.Ordinal);
        Assert.True(mutexIndex >= 0 && baseStartup > mutexIndex);
        Assert.Contains("AlreadyRunningMessage", app, StringComparison.Ordinal);
        Assert.Contains("Shutdown()", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IDialogService", app, StringComparison.Ordinal);
        Assert.DoesNotContain("AsyncDelegateCommand", app, StringComparison.Ordinal);
    }

    [Fact]
    public void Main_window_xaml_declares_the_three_prism_regions()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "MainWindow.xaml"));
        Assert.Contains("prism:RegionManager.RegionName=\"ContentRegion\"", xaml, StringComparison.Ordinal);
        Assert.Contains("prism:RegionManager.RegionName=\"BoardPanelRegion\"", xaml, StringComparison.Ordinal);
        Assert.Contains("prism:RegionManager.RegionName=\"AlarmPanelRegion\"", xaml, StringComparison.Ordinal);
        Assert.Contains("运行监控", File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "NavigationCatalog.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Theme_uses_light_blue_and_accent_0B63CE()
    {
        var appXaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "App.xaml"));
        Assert.Contains("Styles/Themes/Light.Blue.xaml", appXaml, StringComparison.Ordinal);
        Assert.Contains("Styles/Styles.xaml", appXaml, StringComparison.Ordinal);

        var styles = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Styles", "Styles.xaml"));
        Assert.Contains("#0B63CE", styles, StringComparison.Ordinal);
        Assert.Equal("Light.Blue", ThemeTokens.ThemeName);
        Assert.Equal("#0B63CE", ThemeTokens.AccentHex);
    }

    [Fact]
    public void Shell_views_use_view_model_locator()
    {
        var views = Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views");
        foreach (var file in Directory.EnumerateFiles(views, "*View.xaml"))
        {
            if (Path.GetFileName(file) == "ToastHostView.xaml")
            {
                continue;
            }

            var text = File.ReadAllText(file);
            Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void App_project_does_not_reference_community_toolkit_or_prism_dialogs()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "AgingTool.App.csproj"));
        Assert.DoesNotContain("CommunityToolkit.Mvvm", csproj, StringComparison.Ordinal);
        Assert.Contains("MahApps.Metro", csproj, StringComparison.Ordinal);
        Assert.Contains("Prism.DryIoc", csproj, StringComparison.Ordinal);

        var packages = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Packages.props"));
        Assert.Contains("MahApps.Metro\" Version=\"2.4.11\"", packages, StringComparison.Ordinal);
        Assert.Contains("MahApps.Metro.IconPacks.Material\" Version=\"4.11.0\"", packages, StringComparison.Ordinal);
        Assert.DoesNotContain("PackageVersion Include=\"CommunityToolkit.Mvvm\"", packages, StringComparison.Ordinal);
        Assert.DoesNotContain("PackageReference Include=\"CommunityToolkit.Mvvm\"", csproj, StringComparison.Ordinal);

        Assert.DoesNotContain(
            typeof(ThemeTokens).Assembly.GetReferencedAssemblies(),
            reference => reference.Name is "CommunityToolkit.Mvvm" or "Microsoft.Extensions.Hosting");
    }

    [Fact]
    public void Shell_registration_type_lists_navigation_views()
    {
        Assert.Equal("RunMonitorView", ViewNames.Monitor);
        Assert.Equal("DebugView", ViewNames.Debug);
        Assert.Equal("RecipeView", ViewNames.Recipe);
        Assert.Equal("HistoryView", ViewNames.History);
        Assert.Equal("OperationLogView", ViewNames.OperationLog);
        Assert.Equal(ViewNames.OperationLog, ViewNames.Audit);
        Assert.Equal("AccountsView", ViewNames.Accounts);
        Assert.Equal("BoardPanelView", ViewNames.BoardPanel);
        Assert.Equal("AlarmPanelView", ViewNames.AlarmPanel);
        Assert.NotNull(typeof(AppShellRegistration).GetMethod(nameof(AppShellRegistration.Register)));

        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"))
            + File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppServiceRegistration.cs"));
        Assert.Contains("RegisterForNavigation<RunMonitorView, RunMonitorViewModel>", registration, StringComparison.Ordinal);
        Assert.Contains("RegisterForNavigation<OperationLogView, OperationLogViewModel>", registration, StringComparison.Ordinal);
        Assert.Contains("RegisterForNavigation<AccountManagementView, AccountManagementViewModel>", registration, StringComparison.Ordinal);
        Assert.Contains("RegisterForNavigation<BoardPanelView, BoardPanelViewModel>", registration, StringComparison.Ordinal);
        Assert.Contains("RegisterForNavigation<AlarmPanelView, AlarmPanelViewModel>", registration, StringComparison.Ordinal);
        Assert.DoesNotContain("IDialogService", registration, StringComparison.Ordinal);
    }

    [Fact]
    public void Page_xaml_does_not_hard_code_accent_colors()
    {
        var views = Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views");
        foreach (var file in Directory.EnumerateFiles(views, "*.xaml"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("#0B63CE", text, StringComparison.OrdinalIgnoreCase);
        }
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
