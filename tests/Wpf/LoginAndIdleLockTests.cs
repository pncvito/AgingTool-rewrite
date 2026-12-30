using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class LoginAndIdleLockTests
{
    [Fact]
    public void AC_01_1_unsigned_session_shows_login_and_cannot_open_main_pages()
    {
        using var world = SessionWorld.Create();
        world.Session.Start();

        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.IsMainVisible);
        Assert.False(world.Session.CanEnterMainWindow);
        Assert.False(world.Navigator.NavigateToDefault());
        Assert.All(NavigationCatalog.Items, item => Assert.False(world.Navigator.CanNavigate(item.ViewName)));
        Assert.Null(world.Auth.Current);
    }

    [Fact]
    public async Task AC_01_1_successful_login_opens_the_main_window()
    {
        using var world = SessionWorld.Create();
        world.Session.Start();
        var login = world.CreateLogin();
        login.UserName = AuthConstants.BuiltInAdmin;
        login.Password = "changed";
        world.Auth.AddUser(AuthConstants.BuiltInAdmin, "changed", UserRole.Admin);

        await login.LoginAsync();
        await world.Session.CompleteLoginAsync(LoginResult.Succeeded(
            world.Auth.Current!,
            usesDefaultPassword: false));

        Assert.True(world.Windows.IsMainVisible);
        Assert.False(world.Windows.IsLoginVisible);
        Assert.True(world.Session.CanEnterMainWindow);
        Assert.Equal(ViewNames.Monitor, world.Navigator.CurrentView);
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task AC_05_1_default_admin_password_shows_a_change_reminder_until_replaced()
    {
        using var world = SessionWorld.Create();
        world.Session.Start();
        var login = world.CreateLogin();
        login.UserName = AuthConstants.BuiltInAdmin;
        login.Password = AuthConstants.DefaultAdminPassword;

        await login.LoginAsync();
        Assert.NotNull(world.Auth.Current);
        var first = LoginResult.Succeeded(world.Auth.Current, usesDefaultPassword: true, LoginCopy.DefaultPasswordReminder);
        await world.Session.CompleteLoginAsync(first);

        Assert.Contains(world.Dialogs.Informs, message => message.Contains("初始密码", StringComparison.Ordinal));

        Assert.True((await world.Auth.ChangeOwnPasswordAsync(AuthConstants.DefaultAdminPassword, "replaced")).Success);
        await world.Session.SwitchUserAsync();
        world.Dialogs.Informs.Clear();

        login.Reset();
        login.UserName = AuthConstants.BuiltInAdmin;
        login.Password = "replaced";
        await login.LoginAsync();
        var again = LoginResult.Succeeded(world.Auth.Current!, usesDefaultPassword: false);
        await world.Session.CompleteLoginAsync(again);

        Assert.DoesNotContain(world.Dialogs.Informs, message => message.Contains("初始密码", StringComparison.Ordinal));
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task AC_06_1_maintenance_shortcut_signs_in_as_admin_and_opens_main()
    {
        using var world = SessionWorld.Create();
        world.Session.Start();
        var login = world.CreateLogin();

        await login.MaintenanceLoginAsync();
        Assert.Equal(AuthConstants.BuiltInAdmin, world.Auth.Current!.UserName);
        Assert.Equal(UserRole.Admin, world.Auth.Current.Role);

        await world.Session.CompleteLoginAsync(LoginResult.Succeeded(world.Auth.Current, usesDefaultPassword: true));
        Assert.True(world.Windows.IsMainVisible);
        Assert.True(world.Session.CanEnterMainWindow);

        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "LoginWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "LoginWindow.xaml.cs"));
        Assert.Contains("用户名", xaml, StringComparison.Ordinal);
        Assert.Contains("密码", xaml, StringComparison.Ordinal);
        Assert.Contains("登录", xaml, StringComparison.Ordinal);
        Assert.Contains("AgingTool", xaml, StringComparison.Ordinal);
        Assert.Contains("Key.F8", code, StringComparison.Ordinal);
        Assert.Contains("ModifierKeys.Control", code, StringComparison.Ordinal);
        Assert.Contains("ModifierKeys.Shift", code, StringComparison.Ordinal);
        Assert.Contains("ModifierKeys.Alt", code, StringComparison.Ordinal);
        Assert.Contains("Keyboard.Modifiers != required", code, StringComparison.Ordinal);
        Assert.Contains("e.IsRepeat", code, StringComparison.Ordinal);
        Assert.Contains("MaintenanceLoginCommand", code, StringComparison.Ordinal);
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task Switch_user_clears_content_region_and_returns_to_login()
    {
        using var world = SessionWorld.Create();
        world.Auth.SignIn("admin", UserRole.Admin);
        world.Windows.ShowMain();
        world.Navigator.NavigateToDefault();
        world.Dialogs.NextConfirmResult = true;

        var toasts = new ToastService();
        var vm = new MainWindowViewModel(
            world.Auth,
            world.Navigator,
            world.Dialogs,
            toasts,
            new ToastHostViewModel(toasts),
            session: world.Session);
        vm.SwitchUserCommand.Execute();
        await WaitUntilAsync(() => world.Auth.Current is null);

        Assert.Contains(LoginCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.Contains(RegionNames.ContentRegion, world.Regions.ClearedRegions);
        Assert.Null(world.Navigator.CurrentView);
        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.IsMainVisible);
        Assert.False(world.Session.CanEnterMainWindow);
    }

    [Fact]
    public async Task AC_07_1_engineer_idle_fifteen_minutes_returns_to_login_and_aging_keeps_running()
    {
        using var world = SessionWorld.Create();
        world.Auth.SignIn("eng", UserRole.Engineer);
        await world.Engine.StartAsync();
        world.Windows.ShowMain();
        world.Navigator.NavigateToDefault();
        world.Session.IdleLock.Start();

        world.Idle.Idle = AuthConstants.IdleLockAfter;
        world.Clock.Advance(AuthConstants.IdleLockAfter);
        await world.Session.IdleLock.CheckAsync();

        Assert.Null(world.Auth.Current);
        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.IsMainVisible);
        Assert.Contains(RegionNames.ContentRegion, world.Regions.ClearedRegions);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.Equal(0, world.Engine.StopCalls);
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task AC_07_2_open_dialog_suppresses_idle_lock_and_restarts_the_count_after_close()
    {
        using var world = SessionWorld.Create();
        world.Auth.SignIn("admin", UserRole.Admin);
        world.Windows.ShowMain();
        world.Session.IdleLock.Start();

        world.Dialogs.IsOpen = true;
        world.Idle.Idle = TimeSpan.FromMinutes(20);
        world.Clock.Advance(TimeSpan.FromMinutes(20));
        await world.Session.IdleLock.CheckAsync();
        Assert.NotNull(world.Auth.Current);
        Assert.True(world.Windows.IsMainVisible);

        world.Dialogs.IsOpen = false;
        world.Idle.Idle = TimeSpan.FromMinutes(20);
        await world.Session.IdleLock.CheckAsync();
        Assert.NotNull(world.Auth.Current);

        world.Clock.Advance(TimeSpan.FromMinutes(14));
        world.Idle.Idle = TimeSpan.FromMinutes(14);
        await world.Session.IdleLock.CheckAsync();
        Assert.NotNull(world.Auth.Current);

        world.Clock.Advance(TimeSpan.FromMinutes(1));
        world.Idle.Idle = AuthConstants.IdleLockAfter;
        await world.Session.IdleLock.CheckAsync();
        Assert.Null(world.Auth.Current);
        Assert.True(world.Windows.IsLoginVisible);
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task AC_07_2_visible_dialog_probe_also_suppresses_idle_lock()
    {
        using var world = SessionWorld.Create();
        world.Auth.SignIn("eng", UserRole.Engineer);
        world.Session.IdleLock.Start();
        world.DialogsProbe.Visible = true;
        world.Idle.Idle = TimeSpan.FromMinutes(16);
        world.Clock.Advance(TimeSpan.FromMinutes(16));

        await world.Session.IdleLock.CheckAsync();
        Assert.NotNull(world.Auth.Current);
        world.Session.StopIdleLock();
    }

    [Fact]
    public async Task AC_07_3_operator_idle_does_not_lock()
    {
        using var world = SessionWorld.Create();
        world.Auth.SignIn("op", UserRole.Operator);
        world.Windows.ShowMain();
        world.Session.IdleLock.Start();
        world.Idle.Idle = TimeSpan.FromMinutes(30);
        world.Clock.Advance(TimeSpan.FromMinutes(30));

        await world.Session.IdleLock.CheckAsync();
        Assert.NotNull(world.Auth.Current);
        Assert.True(world.Windows.IsMainVisible);
        Assert.False(world.Windows.IsLoginVisible);
        world.Session.StopIdleLock();
    }

    [Fact]
    public void Dialogs_IsOpen_is_true_while_confirm_or_inform_is_showing()
    {
        var presenter = new BlockingConfirmPresenter();
        var dialogs = new AppDialogs(presenter);

        presenter.OnShow = () => Assert.True(dialogs.IsOpen);
        Assert.False(dialogs.IsOpen);
        dialogs.Confirm("继续？");
        Assert.False(dialogs.IsOpen);

        dialogs.Inform("提示内容");
        Assert.False(dialogs.IsOpen);
        Assert.True(presenter.SawOpen);
    }

    [Fact]
    public void Confirm_presenter_does_not_assign_a_hidden_main_window_as_owner()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "WpfConfirmPresenter.cs"));
        Assert.Contains("IsVisible", source, StringComparison.Ordinal);
        Assert.Contains("IsLoaded", source, StringComparison.Ordinal);
        Assert.Contains("CenterScreen", source, StringComparison.Ordinal);
        Assert.Contains("MainWindow", source, StringComparison.Ordinal);
    }

    [Fact]
    public void App_startup_shows_login_before_the_main_window()
    {
        var app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "App.xaml.cs"));
        Assert.Contains("ISessionCoordinator", app, StringComparison.Ordinal);
        Assert.Contains(".Start()", app, StringComparison.Ordinal);
        Assert.Contains("Do not call base.OnInitialized()", app, StringComparison.Ordinal);
        Assert.DoesNotContain("        base.OnInitialized();", app, StringComparison.Ordinal);
        Assert.DoesNotContain("NavigateToDefault()", app, StringComparison.Ordinal);
        Assert.Contains("Visibility.Hidden", app, StringComparison.Ordinal);
    }

    [Fact]
    public void Login_and_idle_lock_types_use_prism_8_commands()
    {
        var loginVm = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "LoginWindowViewModel.cs"));
        Assert.Contains("BindableBase", loginVm, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", loginVm, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", loginVm, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", loginVm, StringComparison.Ordinal);

        Assert.Equal(TimeSpan.FromMinutes(15), AuthConstants.IdleLockAfter);
        Assert.Equal(TimeSpan.FromSeconds(30), AuthConstants.IdleLockCheckInterval);
    }

    [Fact]
    public async Task Idle_lock_evaluates_the_dialog_probe_on_the_configured_dispatcher()
    {
        var auth = new FakeAuthService();
        auth.SignIn("eng", UserRole.Engineer);
        var probe = new ThreadRecordingVisibleDialogProbe();
        var dispatcherThread = 0;
        var idle = new IdleLock(
            auth,
            new RecordingDialogs(),
            new FakeIdleTimeSource(),
            probe,
            () => Task.CompletedTask,
            dispatch: action =>
            {
                dispatcherThread = Environment.CurrentManagedThreadId;
                action();
            });

        idle.Start();
        await Task.Run(idle.CheckAsync);
        idle.Stop();

        Assert.True(probe.Called);
        Assert.Equal(dispatcherThread, probe.ThreadId);
        Assert.NotEqual(0, dispatcherThread);
    }

    [Fact]
    public async Task Idle_lock_loop_survives_a_probe_exception_and_checks_again()
    {
        var auth = new FakeAuthService();
        auth.SignIn("eng", UserRole.Engineer);
        var probe = new FlakyVisibleDialogProbe();
        var errors = new List<Exception>();
        var idle = new IdleLock(
            auth,
            new RecordingDialogs(),
            new FakeIdleTimeSource { Idle = TimeSpan.Zero },
            probe,
            () => Task.CompletedTask,
            onError: errors.Add,
            checkInterval: TimeSpan.FromMilliseconds(40));

        idle.Start();
        await WaitUntilAsync(() => probe.Calls >= 2 && idle.IsRunning);
        Assert.True(idle.IsRunning);
        idle.Stop();

        Assert.True(probe.Calls >= 2);
        Assert.NotEmpty(errors);
        Assert.False(idle.IsRunning);
    }

    [Fact]
    public async Task Main_window_close_shuts_down_but_switch_user_does_not()
    {
        using var world = SessionWorld.Create();
        world.Auth.SignIn("admin", UserRole.Admin);
        world.Windows.ShowMain();
        world.Dialogs.NextConfirmResult = true;

        await world.Session.SwitchUserAsync();
        Assert.False(world.Windows.ShutdownCalled);
        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.IsMainVisible);

        world.Auth.SignIn("admin", UserRole.Admin);
        world.Windows.ShowMain();
        world.Windows.CloseMain();

        Assert.True(world.Windows.ShutdownCalled);
        Assert.True(world.Windows.LoginClosed);
        Assert.False(world.Windows.IsMainVisible);
    }

    [Fact]
    public async Task Closing_login_cancels_an_in_flight_login_without_entering_main()
    {
        var auth = new FakeAuthService { LoginGate = new TaskCompletionSource() };
        var login = new LoginWindowViewModel(auth);
        var succeeded = 0;
        login.LoginSucceeded += _ => succeeded++;
        login.UserName = AuthConstants.BuiltInAdmin;
        login.Password = AuthConstants.DefaultAdminPassword;

        var pending = login.LoginAsync();
        login.CancelPendingLogin();
        auth.LoginGate.TrySetResult();
        await pending;

        Assert.Equal(0, succeeded);
        Assert.False(login.IsBusy);
        Assert.Null(auth.Current);
    }

    [Fact]
    public void CancelLogin_shuts_down_when_the_login_window_is_already_closed()
    {
        using var world = SessionWorld.Create();
        world.Session.Start();
        world.Windows.UserClosedLoginWindow();

        world.Session.CancelLogin();

        Assert.True(world.Windows.ShutdownCalled);
        Assert.Equal(0, world.Windows.CloseLoginCalls);
        Assert.Equal(0, world.Windows.CloseCallsOnAlreadyClosedLogin);
        Assert.False(world.Windows.IsLoginVisible);

        var host = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "WpfShellWindows.cs"));
        Assert.Contains("_loginClosed", host, StringComparison.Ordinal);
        Assert.Contains("if (_loginClosed || _login is null)", host, StringComparison.Ordinal);
        var cancel = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "SessionCoordinator.cs"));
        var cancelIndex = cancel.IndexOf("public void CancelLogin()", StringComparison.Ordinal);
        var stopIndex = cancel.IndexOf("public void StopIdleLock()", StringComparison.Ordinal);
        Assert.True(cancelIndex >= 0 && stopIndex > cancelIndex);
        var cancelBody = cancel[cancelIndex..stopIndex];
        Assert.Contains("Shutdown()", cancelBody, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseLogin()", cancelBody, StringComparison.Ordinal);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 50; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(condition());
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

    private sealed class BlockingConfirmPresenter : IConfirmPresenter
    {
        public Action? OnShow { get; set; }

        public bool SawOpen { get; private set; }

        public bool ShowConfirm(string title, string message)
        {
            OnShow?.Invoke();
            SawOpen = true;
            return false;
        }

        public void ShowInform(string title, string message)
        {
            OnShow?.Invoke();
            SawOpen = true;
        }
    }

    private sealed class ThreadRecordingVisibleDialogProbe : IVisibleDialogProbe
    {
        public bool Called { get; private set; }

        public int ThreadId { get; private set; }

        public bool HasVisibleDialog()
        {
            Called = true;
            ThreadId = Environment.CurrentManagedThreadId;
            return false;
        }
    }

    private sealed class FlakyVisibleDialogProbe : IVisibleDialogProbe
    {
        public int Calls { get; private set; }

        public bool HasVisibleDialog()
        {
            Calls++;
            if (Calls == 1)
            {
                throw new InvalidOperationException("模拟跨线程读取窗口状态失败。");
            }

            return false;
        }
    }

    private sealed class SessionWorld : IDisposable
    {
        private SessionWorld(
            FakeAuthService auth,
            FakeRegionNavigator regions,
            ContentNavigator navigator,
            RecordingDialogs dialogs,
            FakeShellWindows windows,
            FakeIdleTimeSource idle,
            FakeVisibleDialogProbe dialogsProbe,
            ManualTimeProvider clock,
            FakeAgingEngine engine,
            SessionCoordinator session)
        {
            Auth = auth;
            Regions = regions;
            Navigator = navigator;
            Dialogs = dialogs;
            Windows = windows;
            Idle = idle;
            DialogsProbe = dialogsProbe;
            Clock = clock;
            Engine = engine;
            Session = session;
        }

        public FakeAuthService Auth { get; }

        public FakeRegionNavigator Regions { get; }

        public ContentNavigator Navigator { get; }

        public RecordingDialogs Dialogs { get; }

        public FakeShellWindows Windows { get; }

        public FakeIdleTimeSource Idle { get; }

        public FakeVisibleDialogProbe DialogsProbe { get; }

        public ManualTimeProvider Clock { get; }

        public FakeAgingEngine Engine { get; }

        public SessionCoordinator Session { get; }

        public static SessionWorld Create()
        {
            var auth = new FakeAuthService();
            var regions = new FakeRegionNavigator();
            var navigator = new ContentNavigator(auth, regions);
            var dialogs = new RecordingDialogs { NextConfirmResult = true };
            var windows = new FakeShellWindows();
            var idle = new FakeIdleTimeSource();
            var probe = new FakeVisibleDialogProbe();
            var clock = new ManualTimeProvider();
            var engine = new FakeAgingEngine();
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
            return new SessionWorld(auth, regions, navigator, dialogs, windows, idle, probe, clock, engine, session);
        }

        public LoginWindowViewModel CreateLogin() => new(Auth, Clock);

        public void Dispose() => Session.StopIdleLock();
    }
}
