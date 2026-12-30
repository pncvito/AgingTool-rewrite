using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Events;
using Prism.Regions;

namespace AgingTool.Tests.Wpf;

/// <summary>
/// T29: role matrix, switch-user / idle-lock refresh, singleton page commands,
/// and direct-navigation guards (SPEC §2, FR-38, AC-38.*).
/// </summary>
public class T29PermissionAssemblyTests
{
    [Theory]
    [InlineData(UserRole.Operator, "操作员", true, false, false, true)]
    [InlineData(UserRole.Engineer, "工程师", true, true, true, true)]
    [InlineData(UserRole.Admin, "管理员", true, true, true, true)]
    public void Role_matrix_covers_navigation_title_and_page_gates(
        UserRole role,
        string chineseRole,
        bool canMonitorActions,
        bool canDebug,
        bool canEditRecipe,
        bool canManageAccountsPage)
    {
        using var world = PermissionWorld.Create(role);

        Assert.Equal(chineseRole, world.Shell.RoleText);
        Assert.Equal(world.UserName + "（" + chineseRole + "）", world.Shell.UserDisplay);
        Assert.DoesNotContain(role.ToString(), world.Shell.UserDisplay, StringComparison.Ordinal);

        Assert.True(Item(world.Shell, ViewNames.Monitor).IsEnabled);
        Assert.True(Item(world.Shell, ViewNames.History).IsEnabled);
        Assert.True(Item(world.Shell, ViewNames.OperationLog).IsEnabled);
        Assert.Equal(canManageAccountsPage, Item(world.Shell, ViewNames.Accounts).IsEnabled);
        Assert.Equal(canDebug, Item(world.Shell, ViewNames.Debug).IsEnabled);
        Assert.Equal(canEditRecipe, Item(world.Shell, ViewNames.Recipe).IsEnabled);

        Assert.Equal(canDebug, world.Navigator.CanNavigate(ViewNames.Debug));
        Assert.Equal(canEditRecipe, world.Navigator.CanNavigate(ViewNames.Recipe));
        Assert.True(world.Navigator.CanNavigate(ViewNames.Monitor));
        Assert.True(world.Navigator.CanNavigate(ViewNames.History));
        Assert.True(world.Navigator.CanNavigate(ViewNames.OperationLog));
        Assert.True(world.Navigator.CanNavigate(ViewNames.Accounts));

        world.Monitor.OnNavigatedTo(null!);
        world.Motion.Connect();
        world.Monitor.OnNavigatedTo(null!);
        Assert.Equal(canMonitorActions, world.Monitor.StartCommand.CanExecute());
        Assert.Equal(canMonitorActions, world.Monitor.HomeCommand.CanExecute());
        Assert.False(world.Monitor.IsLineStationReadOnly);
        Assert.True(world.Monitor.SaveLineStationCommand.CanExecute());

        world.Debug.OnNavigatedTo(null!);
        Assert.Equal(canDebug, world.Debug.HasManualDebugPermission);
        Assert.Equal(canDebug, world.Debug.CanOperate);
        Assert.Equal(canDebug, world.Debug.StopAllCommand.CanExecute());
        Assert.Equal(canDebug, world.Debug.RefreshCommand.CanExecute());

        world.Recipe.OnNavigatedTo(null!);
        Assert.Equal(!canEditRecipe, world.Recipe.IsReadOnly);
        Assert.Equal(canEditRecipe, world.Recipe.SaveCommand.CanExecute());
        Assert.Equal(canEditRecipe, world.Recipe.LoadCommand.CanExecute());
        Assert.Equal(canEditRecipe, world.Recipe.AddStepCommand.CanExecute());

        world.History.OnNavigatedTo(null!);
        Assert.True(world.History.QueryCommand.CanExecute());
        Assert.True(world.History.ExportCommand.CanExecute());

        world.OperationLog.OnNavigatedTo(null!);
        Assert.True(world.OperationLog.QueryCommand.CanExecute());
        Assert.True(world.OperationLog.ExportCommand.CanExecute());

        world.Accounts.OnNavigatedTo(Navigate(ViewNames.Accounts));
        Assert.True(world.Accounts.ChangePasswordCommand.CanExecute());
        Assert.Equal(role == UserRole.Admin, world.Accounts.CanManageAccounts);
        Assert.Equal(role == UserRole.Admin, world.Accounts.AddUserCommand.CanExecute());
    }

    [Fact]
    public void Operator_can_start_stop_home_and_cannot_open_privileged_pages()
    {
        using var world = PermissionWorld.Create(UserRole.Operator);
        world.Motion.Connect();
        world.Monitor.OnNavigatedTo(null!);

        Assert.True(world.Monitor.StartCommand.CanExecute());
        Assert.True(world.Monitor.HomeCommand.CanExecute());
        world.Engine.SetState(AgingEngineState.Running);
        Assert.True(world.Monitor.StopCommand.CanExecute());
        Assert.True(world.Monitor.IsLineStationReadOnly);

        Assert.True(world.Navigator.Navigate(ViewNames.Monitor));
        Assert.False(world.Navigator.Navigate(ViewNames.Debug));
        Assert.False(world.Navigator.Navigate(ViewNames.Recipe));
        Assert.Equal(ViewNames.Monitor, world.Navigator.CurrentView);
        Assert.DoesNotContain(world.Regions.Requests, request => request.View is ViewNames.Debug or ViewNames.Recipe);
    }

    [Fact]
    public void Production_region_navigator_refuses_operator_debug_from_monitor_and_allows_leaving_debug_after_role_drop()
    {
        var auth = new FakeAuthService();
        auth.SignIn("op", UserRole.Operator);
        var manager = new FakeRegionManager();
        var regions = new PrismRegionNavigator(manager, auth);
        var navigator = new ContentNavigator(auth, regions);

        Assert.True(navigator.Navigate(ViewNames.Monitor));
        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
        Assert.Contains(manager.NavigateRequests, request => request is { Region: RegionNames.ContentRegion, View: ViewNames.Monitor });

        manager.NavigateRequests.Clear();
        Assert.False(navigator.Navigate(ViewNames.Debug));
        Assert.False(navigator.Navigate(ViewNames.Recipe));
        Assert.False(regions.RequestNavigate(RegionNames.ContentRegion, ViewNames.Debug));
        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
        Assert.Empty(manager.NavigateRequests);

        auth.SignIn("eng", UserRole.Engineer);
        Assert.True(navigator.Navigate(ViewNames.Debug));
        Assert.Equal(ViewNames.Debug, navigator.CurrentView);

        auth.SignIn("op", UserRole.Operator);
        Assert.True(navigator.Navigate(ViewNames.Monitor));
        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
        Assert.Contains(manager.NavigateRequests, request => request.View == ViewNames.Monitor);
        Assert.False(navigator.Navigate(ViewNames.Debug));
        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
    }

    [Fact]
    public void Production_region_navigator_refuses_privileged_pages_when_content_region_is_empty()
    {
        var auth = new FakeAuthService();
        auth.SignIn("op", UserRole.Operator);
        var manager = new FakeRegionManager();
        var regions = new PrismRegionNavigator(manager, auth);
        var navigator = new ContentNavigator(auth, regions);

        Assert.Null(navigator.CurrentView);
        Assert.False(regions.RequestNavigate(RegionNames.ContentRegion, ViewNames.Debug));
        Assert.False(navigator.Navigate(ViewNames.Recipe));
        Assert.Null(navigator.CurrentView);
        Assert.Empty(manager.NavigateRequests);

        Assert.True(regions.RequestNavigate(RegionNames.BoardPanelRegion, ViewNames.BoardPanel));
        Assert.Contains(manager.NavigateRequests, request => request is { Region: RegionNames.BoardPanelRegion, View: ViewNames.BoardPanel });
    }

    [Fact]
    public void Content_navigator_keeps_current_view_when_region_navigation_fails()
    {
        var auth = new FakeAuthService();
        auth.SignIn("eng", UserRole.Engineer);
        var regions = new FakeRegionNavigator();
        var navigator = new ContentNavigator(auth, regions);

        Assert.True(navigator.Navigate(ViewNames.Monitor));
        regions.NextNavigateResult = false;
        Assert.False(navigator.Navigate(ViewNames.Debug));
        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
        Assert.DoesNotContain(regions.Requests, request => request.View == ViewNames.Debug);
    }

    [Theory]
    [InlineData(UserRole.Admin, UserRole.Operator)]
    [InlineData(UserRole.Operator, UserRole.Admin)]
    [InlineData(UserRole.Engineer, UserRole.Operator)]
    [InlineData(UserRole.Operator, UserRole.Engineer)]
    [InlineData(UserRole.Admin, UserRole.Engineer)]
    [InlineData(UserRole.Engineer, UserRole.Admin)]
    public async Task Switch_user_refreshes_navigation_landing_page_and_singleton_commands(
        UserRole from,
        UserRole to)
    {
        using var world = PermissionWorld.Create(from);
        world.Motion.Connect();
        world.ConnectDebugBoard();
        await world.LoginAsync(from);

        var privileged = from == UserRole.Operator ? ViewNames.History : ViewNames.Debug;
        Assert.True(world.Navigator.Navigate(privileged));
        world.Shell.RefreshFromAuth();
        Assert.Equal(privileged, world.Navigator.CurrentView);

        world.Recipe.OnNavigatedTo(null!);
        world.Debug.OnNavigatedTo(null!);
        world.Accounts.OnNavigatedTo(Navigate(ViewNames.Accounts));
        world.Monitor.OnNavigatedTo(null!);

        world.Dialogs.NextConfirmResult = true;
        await world.Session.SwitchUserAsync();

        Assert.Null(world.Auth.Current);
        Assert.Null(world.Navigator.CurrentView);
        Assert.Contains(RegionNames.ContentRegion, world.Regions.ClearedRegions);
        Assert.False(world.Navigator.Navigate(ViewNames.Debug));

        await world.LoginAsync(to);

        Assert.Equal(ViewNames.Monitor, world.Navigator.CurrentView);
        Assert.Equal(RoleDisplay.ToChinese(to), world.Shell.RoleText);
        Assert.Equal(to != UserRole.Operator, Item(world.Shell, ViewNames.Debug).IsEnabled);
        Assert.Equal(to != UserRole.Operator, Item(world.Shell, ViewNames.Recipe).IsEnabled);
        Assert.Equal(ViewNames.Monitor, world.Shell.NavItems.Single(item => item.IsSelected).ViewName);

        world.Monitor.OnNavigatedTo(null!);
        world.Debug.OnNavigatedTo(null!);
        world.Recipe.OnNavigatedTo(null!);
        world.Accounts.OnNavigatedTo(Navigate(ViewNames.Accounts));
        world.History.OnNavigatedTo(null!);
        world.OperationLog.OnNavigatedTo(null!);

        Assert.True(world.Monitor.StartCommand.CanExecute());
        Assert.True(world.Monitor.HomeCommand.CanExecute());
        Assert.False(world.Monitor.IsLineStationReadOnly);
        Assert.Equal(to != UserRole.Operator, world.Debug.HasManualDebugPermission);
        Assert.Equal(to != UserRole.Operator, world.Debug.StopAllCommand.CanExecute());
        Assert.Equal(to == UserRole.Operator, world.Recipe.IsReadOnly);
        Assert.Equal(to != UserRole.Operator, world.Recipe.SaveCommand.CanExecute());
        Assert.Equal(to == UserRole.Admin, world.Accounts.CanManageAccounts);
        Assert.True(world.Accounts.ChangePasswordCommand.CanExecute());
        Assert.True(world.History.QueryCommand.CanExecute());
        Assert.True(world.OperationLog.QueryCommand.CanExecute());

        Assert.Equal(to != UserRole.Operator, world.Navigator.Navigate(ViewNames.Debug));
        if (to == UserRole.Operator)
        {
            Assert.Equal(ViewNames.Monitor, world.Navigator.CurrentView);
            Assert.False(world.Navigator.Navigate(ViewNames.Recipe));
            Assert.Equal(ViewNames.Monitor, world.Navigator.CurrentView);
        }
        else
        {
            Assert.True(world.Navigator.Navigate(ViewNames.Recipe));
            Assert.Equal(ViewNames.Recipe, world.Navigator.CurrentView);
        }

        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task Idle_lock_then_operator_login_lands_on_monitor_without_engineer_pages()
    {
        using var world = PermissionWorld.Create(UserRole.Engineer);
        world.Motion.Connect();
        world.ConnectDebugBoard();
        await world.LoginAsync(UserRole.Engineer);
        Assert.True(world.Navigator.Navigate(ViewNames.Debug));
        world.Debug.OnNavigatedTo(null!);
        Assert.True(world.Debug.StopAllCommand.CanExecute());

        world.Idle.Idle = AuthConstants.IdleLockAfter;
        world.Clock.Advance(AuthConstants.IdleLockAfter);
        await world.Session.IdleLock.CheckAsync();

        Assert.Null(world.Auth.Current);
        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Debug.StopAllCommand.CanExecute());
        Assert.False(world.Navigator.Navigate(ViewNames.Debug));

        await world.LoginAsync(UserRole.Operator);

        Assert.Equal(ViewNames.Monitor, world.Navigator.CurrentView);
        Assert.Equal("操作员", world.Shell.RoleText);
        Assert.False(Item(world.Shell, ViewNames.Debug).IsEnabled);
        Assert.False(Item(world.Shell, ViewNames.Recipe).IsEnabled);
        world.Debug.OnNavigatedTo(null!);
        world.Recipe.OnNavigatedTo(null!);
        world.Monitor.OnNavigatedTo(null!);
        Assert.False(world.Debug.CanOperate);
        Assert.True(world.Recipe.IsReadOnly);
        Assert.True(world.Monitor.StartCommand.CanExecute());
        Assert.False(world.Monitor.IsLineStationReadOnly);
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task Signed_out_direct_navigation_and_stale_commands_are_blocked()
    {
        using var world = PermissionWorld.Create(UserRole.Admin);
        world.Motion.Connect();
        world.Monitor.OnNavigatedTo(null!);
        world.Debug.OnNavigatedTo(null!);
        world.Recipe.OnNavigatedTo(null!);
        world.Accounts.OnNavigatedTo(Navigate(ViewNames.Accounts));
        world.History.OnNavigatedTo(null!);
        world.OperationLog.OnNavigatedTo(null!);

        await world.Auth.LogoutAsync();
        world.Shell.RefreshFromAuth();

        Assert.Equal(RoleDisplay.SignedOut, world.Shell.RoleText);
        Assert.All(world.Shell.NavItems, item => Assert.False(item.IsEnabled));
        Assert.False(world.Navigator.NavigateToDefault());
        Assert.False(world.Navigator.Navigate(ViewNames.Monitor));
        Assert.False(world.Navigator.Navigate(ViewNames.Debug));
        Assert.False(world.Navigator.Navigate(ViewNames.Recipe));
        Assert.False(world.Navigator.Navigate(ViewNames.History));
        Assert.False(world.Navigator.Navigate(ViewNames.OperationLog));
        Assert.False(world.Navigator.Navigate(ViewNames.Accounts));
        Assert.False(world.Monitor.StartCommand.CanExecute());
        Assert.False(world.Monitor.HomeCommand.CanExecute());
        Assert.False(world.Debug.StopAllCommand.CanExecute());
        Assert.False(world.Recipe.SaveCommand.CanExecute());
        Assert.False(world.Recipe.LoadCommand.CanExecute());
        Assert.False(world.History.QueryCommand.CanExecute());
        Assert.False(world.OperationLog.QueryCommand.CanExecute());
        Assert.False(world.Accounts.ChangePasswordCommand.CanExecute());
        Assert.False(world.Accounts.AddUserCommand.CanExecute());
    }

    [Fact]
    public async Task Stale_admin_account_commands_fail_after_switch_to_operator()
    {
        using var world = PermissionWorld.Create(UserRole.Admin);
        world.Accounts.OnNavigatedTo(Navigate(ViewNames.Accounts));
        Assert.True(world.Accounts.AddUserCommand.CanExecute());

        world.Accounts.OnNavigatedFrom(Navigate(ViewNames.Accounts));
        world.Auth.SignIn("op", UserRole.Operator);

        world.Accounts.NewUserName = "other";
        world.Accounts.NewUserPassword = "secret";
        await world.Accounts.AddUserAsync();

        Assert.False(world.Accounts.AddUserCommand.CanExecute());
        Assert.DoesNotContain(world.Auth.ListAccounts(), account => account.UserName == "other");
        Assert.Contains("管理员", world.Accounts.AdminErrorText, StringComparison.Ordinal);
    }

    private static NavItemViewModel Item(MainWindowViewModel vm, string viewName) =>
        vm.NavItems.Single(item => item.ViewName == viewName);

    private static NavigationContext Navigate(string viewName) =>
        new(null!, new Uri(viewName, UriKind.Relative));

    private sealed class PermissionWorld : IDisposable
    {
        private PermissionWorld(
            FakeAuthService auth,
            FakeRegionNavigator regions,
            ContentNavigator navigator,
            RecordingDialogs dialogs,
            FakeShellWindows windows,
            FakeIdleTimeSource idle,
            ManualTimeProvider clock,
            FakeAgingEngine engine,
            FakeMotionAdapter motion,
            SessionCoordinator session,
            MainWindowViewModel shell,
            RunMonitorViewModel monitor,
            DebugViewModel debug,
            RecipeViewModel recipe,
            HistoryViewModel history,
            OperationLogViewModel operationLog,
            AccountManagementViewModel accounts)
        {
            Auth = auth;
            Regions = regions;
            Navigator = navigator;
            Dialogs = dialogs;
            Windows = windows;
            Idle = idle;
            Clock = clock;
            Engine = engine;
            Motion = motion;
            Session = session;
            Shell = shell;
            Monitor = monitor;
            Debug = debug;
            Recipe = recipe;
            History = history;
            OperationLog = operationLog;
            Accounts = accounts;
        }

        public FakeAuthService Auth { get; }

        public FakeRegionNavigator Regions { get; }

        public ContentNavigator Navigator { get; }

        public RecordingDialogs Dialogs { get; }

        public FakeShellWindows Windows { get; }

        public FakeIdleTimeSource Idle { get; }

        public ManualTimeProvider Clock { get; }

        public FakeAgingEngine Engine { get; }

        public FakeMotionAdapter Motion { get; }

        public SessionCoordinator Session { get; }

        public MainWindowViewModel Shell { get; }

        public RunMonitorViewModel Monitor { get; }

        public DebugViewModel Debug { get; }

        public RecipeViewModel Recipe { get; }

        public HistoryViewModel History { get; }

        public OperationLogViewModel OperationLog { get; }

        public AccountManagementViewModel Accounts { get; }

        public string UserName => Auth.Current?.UserName ?? "";

        public static PermissionWorld Create(UserRole role)
        {
            SynchronizationContext.SetSynchronizationContext(new ImmediateSynchronizationContext());
            var auth = new FakeAuthService();
            var userName = NameOf(role);
            auth.AddUser("op", "op-pass", UserRole.Operator);
            auth.AddUser("eng", "eng-pass", UserRole.Engineer);
            auth.SignIn(userName, role);

            var regions = new FakeRegionNavigator();
            var navigator = new ContentNavigator(auth, regions);
            var dialogs = new RecordingDialogs { NextConfirmResult = true };
            var windows = new FakeShellWindows();
            var idle = new FakeIdleTimeSource();
            var probe = new FakeVisibleDialogProbe();
            var clock = new ManualTimeProvider();
            var engine = new FakeAgingEngine();
            var motion = new FakeMotionAdapter();
            var busy = new FakeMachineBusyProbe(engine);
            var protection = new ExitProtection(engine, busy, dialogs, auth: auth);
            var session = new SessionCoordinator(
                auth,
                navigator,
                regions,
                dialogs,
                windows,
                idle,
                probe,
                protection,
                clock);
            var toasts = new ToastService();
            var shell = new MainWindowViewModel(
                auth,
                navigator,
                dialogs,
                toasts,
                new ToastHostViewModel(toasts),
                session: session);

            var reports = new FakeBurnInReportService();
            var store = new FakeBurnInConfigStore();
            var dirty = new BurnInConfigDirtyState();
            var events = new EventAggregator();
            var monitor = new RunMonitorViewModel(
                engine,
                motion,
                reports,
                auth,
                store,
                dirty,
                events,
                dialogs,
                new FakeToastService(),
                new ManualCoordinateRefreshTimer(),
                action => action());
            var debug = new DebugViewModel(
                new FakeDebugService(),
                motion,
                auth,
                dialogs,
                new FakeToastService(),
                new ManualCoordinateRefreshTimer(),
                action => action());
            var recipe = new RecipeViewModel(
                store,
                new BurnInConfigValidator(),
                new FakeDebugService(),
                engine,
                auth,
                dirty,
                motion,
                new FakeOperationLog(),
                dialogs,
                new FakeToastService(),
                action => action());
            var history = new HistoryViewModel(
                new FakeHistoryService(),
                reports,
                auth,
                new FakeOperationLog(),
                dialogs,
                toasts,
                new FakeFileSaveDialog(),
                TimeProvider.System,
                action => action());
            var operationLog = new OperationLogViewModel(
                new FakeOperationLog(),
                auth,
                dialogs,
                toasts,
                Path.GetTempPath(),
                TimeProvider.System,
                action => action());
            var accounts = new AccountManagementViewModel(auth, dialogs, toasts, action => action());

            return new PermissionWorld(
                auth,
                regions,
                navigator,
                dialogs,
                windows,
                idle,
                clock,
                engine,
                motion,
                session,
                shell,
                monitor,
                debug,
                recipe,
                history,
                operationLog,
                accounts);
        }

        public async Task LoginAsync(UserRole role)
        {
            var userName = NameOf(role);
            Auth.SignIn(userName, role);
            Windows.ShowMain();
            await Session.CompleteLoginAsync(LoginResult.Succeeded(Auth.Current!, usesDefaultPassword: false));
            Shell.RefreshFromAuth();
        }

        public void ConnectDebugBoard()
        {
            Motion.Config = new AgingTool.Shared.Contracts.Motion.MotionConfigProjection
            {
                Axes =
                [
                    new AgingTool.Shared.Contracts.Motion.AxisInfo { Name = "AbsAxis", HomeKind = AgingTool.Shared.Contracts.Motion.AxisHomeKind.AbsoluteEncoder, HomeOrder = 1 },
                ],
                AxisGroups = [new AgingTool.Shared.Contracts.Motion.AxisGroupInfo { Name = "Carrier", Axes = ["AbsAxis"] }],
                Speeds = [new AgingTool.Shared.Contracts.Motion.SpeedProfile { Name = "低速", MoveVel = 10, MaxVel = 50 }],
                Cylinders = [new AgingTool.Shared.Contracts.Motion.CylinderInfo { Name = "Clamp" }],
                DigitalInputs = [new AgingTool.Shared.Contracts.Motion.DiInfo { Name = "Door", Channel = 1 }],
                DigitalOutputs = [new AgingTool.Shared.Contracts.Motion.DoInfo { Name = "Lamp", Channel = 2 }],
            };
            Motion.SetAxes(new AgingTool.Shared.Contracts.Motion.AxisStatus { Name = "AbsAxis", CommandPosition = 1.5, IsHomed = true, Enabled = true });
            Motion.SetCylinders(new AgingTool.Shared.Contracts.Motion.CylinderStatus { Name = "Clamp", Retracted = true, Extended = true });
            Motion.SetInputs(new AgingTool.Shared.Contracts.Motion.IoSample { Name = "Door", Channel = 1, Value = false });
            Motion.SetOutputs(new AgingTool.Shared.Contracts.Motion.IoSample { Name = "Lamp", Channel = 2, Value = false });
            Motion.Connect();
        }

        public void Dispose()
        {
            Session.StopIdleLock();
            Shell.Dispose();
            Monitor.Dispose();
            Debug.Dispose();
            Recipe.Dispose();
            History.Dispose();
            OperationLog.Dispose();
            Accounts.Dispose();
        }

        private static string NameOf(UserRole role) => role switch
        {
            UserRole.Admin => "admin",
            UserRole.Engineer => "eng",
            _ => "op",
        };
    }
}
