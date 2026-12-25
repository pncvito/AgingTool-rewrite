using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class ExitSwitchShutdownProtectionTests
{
    [Fact]
    public async Task AC_14_2_exit_while_running_cancel_keeps_aging_and_main_window()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();
        world.Dialogs.NextConfirmResult = false;

        var exited = await world.Session.RequestExitAsync();

        Assert.False(exited);
        Assert.Contains(ExitProtectionCopy.ExitConfirm, world.Dialogs.Confirms);
        Assert.Equal(0, world.Engine.StopCalls);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.True(world.Windows.IsMainVisible);
        Assert.False(world.Windows.ShutdownCalled);
        Assert.False(world.Session.ExitApproved);
    }

    [Fact]
    public async Task AC_14_2_exit_while_running_confirm_stops_aging_and_closes()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();
        world.Dialogs.NextConfirmResult = true;

        var exited = await world.Session.RequestExitAsync();

        Assert.True(exited);
        Assert.Contains(ExitProtectionCopy.ExitConfirm, world.Dialogs.Confirms);
        Assert.Equal(1, world.Engine.StopCalls);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.True(world.Windows.ShutdownCalled);
        Assert.True(world.Session.ExitApproved);
        Assert.False(world.Windows.IsMainVisible);
    }

    [Fact]
    public async Task Exit_while_idle_closes_without_a_confirm_prompt()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        world.Dialogs.NextConfirmResult = false;

        Assert.True(world.Session.CanCloseImmediately());
        var exited = await world.Session.RequestExitAsync();

        Assert.True(exited);
        Assert.Empty(world.Dialogs.Confirms);
        Assert.Equal(0, world.Engine.StopCalls);
        Assert.True(world.Windows.ShutdownCalled);
        Assert.True(world.Windows.LoginClosed);
    }

    [Fact]
    public async Task Switch_user_while_running_cancel_keeps_session_and_aging()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();
        world.Dialogs.NextConfirmResult = false;

        await world.Session.SwitchUserAsync();

        Assert.Contains(ExitProtectionCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.DoesNotContain(LoginCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.Equal(0, world.Engine.StopCalls);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.NotNull(world.Auth.Current);
        Assert.True(world.Windows.IsMainVisible);
        Assert.False(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.ShutdownCalled);
    }

    [Fact]
    public async Task Switch_user_while_running_confirm_stops_aging_and_returns_to_login()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();
        world.Dialogs.NextConfirmResult = true;

        await world.Session.SwitchUserAsync();

        Assert.Contains(ExitProtectionCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.Equal(1, world.Engine.StopCalls);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Null(world.Auth.Current);
        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.IsMainVisible);
        Assert.False(world.Windows.ShutdownCalled);
        Assert.Contains(RegionNames.ContentRegion, world.Regions.ClearedRegions);
    }

    [Fact]
    public async Task Switch_user_while_idle_keeps_the_existing_confirm_and_does_not_stop_aging()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        world.Dialogs.NextConfirmResult = true;

        await world.Session.SwitchUserAsync();

        Assert.Contains(LoginCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.DoesNotContain(ExitProtectionCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.Equal(0, world.Engine.StopCalls);
        Assert.True(world.Windows.IsLoginVisible);
        Assert.False(world.Windows.ShutdownCalled);
    }

    [Fact]
    public async Task Switch_user_while_idle_cancel_stays_on_main()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        world.Dialogs.NextConfirmResult = false;

        await world.Session.SwitchUserAsync();

        Assert.Contains(LoginCopy.SwitchUserConfirm, world.Dialogs.Confirms);
        Assert.NotNull(world.Auth.Current);
        Assert.True(world.Windows.IsMainVisible);
        Assert.False(world.Windows.IsLoginVisible);
    }

    [Fact]
    public async Task AC_14_3_session_ending_while_running_is_cancelled_with_chinese_reason()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();

        var cancelled = world.Protection.TryCancelSessionEnding();

        Assert.True(cancelled);
        Assert.Equal(ExitProtectionCopy.AgingBlocksSessionEnd, world.Protection.LastSessionEndReason);
        Assert.Empty(world.Dialogs.Informs);
        world.Protection.ShowSessionEndNotice();
        Assert.Contains(ExitProtectionCopy.AgingBlocksSessionEnd, world.Dialogs.Informs);
        Assert.Contains("仍要关机", world.Protection.LastSessionEndReason, StringComparison.Ordinal);
        Assert.Contains("拦截", world.Protection.LastSessionEndReason, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.Equal(0, world.Engine.StopCalls);
        Assert.Contains(
            world.OperationLog.Recorded,
            entry => entry.Action == ExitProtectionCopy.SessionEndAuditAction
                && entry.Detail == ExitProtectionCopy.AgingBlocksSessionEnd);
    }

    [Fact]
    public void AC_14_3_session_ending_while_idle_is_not_intercepted()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();

        var cancelled = world.Protection.TryCancelSessionEnding();

        Assert.False(cancelled);
        Assert.Null(world.Protection.LastSessionEndReason);
        Assert.Empty(world.Dialogs.Informs);
        Assert.Empty(world.OperationLog.Recorded);
    }

    [Theory]
    [InlineData(AgingEngineState.Prechecking)]
    [InlineData(AgingEngineState.Paused)]
    [InlineData(AgingEngineState.Stopping)]
    public async Task Exit_confirm_covers_active_aging_states(AgingEngineState state)
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        world.Engine.SetState(state);
        world.Dialogs.NextConfirmResult = false;

        Assert.False(world.Session.CanCloseImmediately());
        Assert.False(await world.Session.RequestExitAsync());
        Assert.Contains(ExitProtectionCopy.ExitConfirm, world.Dialogs.Confirms);
        Assert.Equal(state, world.Engine.State);
        Assert.False(world.Windows.ShutdownCalled);
    }

    [Fact]
    public void Session_ending_intercepts_reset_homing_and_travel_search()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();

        world.Busy.BoardResetting = true;
        Assert.True(world.Protection.TryCancelSessionEnding());
        Assert.Equal(ExitProtectionCopy.ResetBlocksSessionEnd, world.Protection.LastSessionEndReason);
        world.Busy.BoardResetting = false;
        world.Dialogs.Informs.Clear();

        world.Engine.IsHoming = true;
        Assert.True(world.Protection.TryCancelSessionEnding());
        Assert.Equal(ExitProtectionCopy.HomeBlocksSessionEnd, world.Protection.LastSessionEndReason);
        world.Engine.IsHoming = false;
        world.Dialogs.Informs.Clear();

        world.Busy.FindingTravel = true;
        Assert.True(world.Protection.TryCancelSessionEnding());
        Assert.Equal(ExitProtectionCopy.FindTravelBlocksSessionEnd, world.Protection.LastSessionEndReason);
    }

    [Fact]
    public async Task Confirmed_exit_waits_for_stop_wrap_up_before_shutdown()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();
        world.Dialogs.NextConfirmResult = true;
        world.Engine.StopGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = world.Session.RequestExitAsync();
        await WaitUntilAsync(() => world.Engine.StopCalls == 1);
        Assert.False(pending.IsCompleted);
        Assert.False(world.Windows.ShutdownCalled);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);

        world.Engine.StopGate.TrySetResult();
        Assert.True(await pending);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.True(world.Windows.ShutdownCalled);
    }

    [Fact]
    public async Task Failed_stop_keeps_the_main_window_open()
    {
        using var world = ProtectionWorld.Create();
        world.SignInAndShowMain();
        await world.Engine.StartAsync();
        world.Dialogs.NextConfirmResult = true;
        world.Engine.StopResult = AgingTool.Shared.Contracts.OperationResult.Fail("轴未能停止。");

        var exited = await world.Session.RequestExitAsync();

        Assert.False(exited);
        Assert.Contains(world.Dialogs.Informs, message => message.Contains("轴未能停止", StringComparison.Ordinal));
        Assert.True(world.Windows.IsMainVisible);
        Assert.False(world.Windows.ShutdownCalled);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
    }

    [Fact]
    public async Task Idle_lock_still_leaves_aging_running()
    {
        using var world = ProtectionWorld.Create();
        world.Auth.SignIn("eng", UserRole.Engineer);
        await world.Engine.StartAsync();
        world.Windows.ShowMain();
        world.Session.IdleLock.Start();
        world.Idle.Idle = AuthConstants.IdleLockAfter;
        world.Clock.Advance(AuthConstants.IdleLockAfter);

        await world.Session.IdleLock.CheckAsync();

        Assert.Null(world.Auth.Current);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.Equal(0, world.Engine.StopCalls);
        Assert.Empty(world.Dialogs.Confirms);
        world.Session.StopIdleLock();
    }

    [Fact]
    public void Confirm_copy_defaults_match_dialog_policy()
    {
        Assert.False(ConfirmDialogPolicy.DefaultResult);
        Assert.Contains("是否退出？", ExitProtectionCopy.ExitConfirm, StringComparison.Ordinal);
        Assert.Contains("是否切换用户？", ExitProtectionCopy.SwitchUserConfirm, StringComparison.Ordinal);
    }

    [Fact]
    public void App_and_shell_wire_closing_and_session_ending()
    {
        var app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "App.xaml.cs"));
        Assert.Contains("OnSessionEnding", app, StringComparison.Ordinal);
        Assert.Contains("e.Cancel = true", app, StringComparison.Ordinal);
        Assert.Contains("TryCancelSessionEnding", app, StringComparison.Ordinal);
        Assert.Contains("ShutdownBlockReasonCreate", app, StringComparison.Ordinal);
        Assert.Contains("ShutdownBlockReasonDestroy", app, StringComparison.Ordinal);
        Assert.Contains("ReleaseShutdownBlockReason", app, StringComparison.Ordinal);
        Assert.Contains("BeginInvoke", app, StringComparison.Ordinal);
        Assert.Contains("ShowSessionEndNotice", app, StringComparison.Ordinal);
        Assert.DoesNotContain("AsyncDelegateCommand", app, StringComparison.Ordinal);
        Assert.DoesNotContain("IDialogService", app, StringComparison.Ordinal);

        var shell = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "WpfShellWindows.cs"));
        Assert.Contains("OnMainClosing", shell, StringComparison.Ordinal);
        Assert.Contains("OnLoginClosing", shell, StringComparison.Ordinal);
        Assert.Contains("CanCloseImmediately", shell, StringComparison.Ordinal);
        Assert.Contains("RequestExitAsync", shell, StringComparison.Ordinal);
        Assert.Contains("e.Cancel = true", shell, StringComparison.Ordinal);

        var session = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Services", "SessionCoordinator.cs"));
        Assert.Contains("ConfirmAndStopForSwitchUserAsync", session, StringComparison.Ordinal);
        Assert.Contains("LockDueToIdleAsync() => ReturnToLoginAsync()", session, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", session, StringComparison.Ordinal);
    }

    [Fact]
    public void Machine_busy_probe_treats_resetting_as_busy()
    {
        var engine = new FakeAgingEngine();
        var motion = new FakeMotionAdapter { ConnectionState = MotionConnectionState.Resetting };
        var debug = new FakeDebugFlags();
        var probe = new MachineBusyProbe(engine, motion, debug);

        Assert.True(probe.IsBoardResetting);
        engine.SetState(AgingEngineState.Running);
        Assert.True(probe.IsAgingInProgress);
        engine.IsHoming = true;
        Assert.True(probe.IsHoming);
        debug.Finding = true;
        Assert.True(probe.IsFindingTravel);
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

    private sealed class FakeDebugFlags : AgingTool.Shared.Contracts.Debug.IDebugService
    {
        public bool Homing { get; set; }

        public bool Finding { get; set; }

        public bool IsHoming => Homing;

        public bool IsFindingTravel => Finding;

        public AgingTool.Shared.Contracts.Debug.DebugGate GetGate() => new() { MotionAllowed = true, OutputAllowed = true };

        public AgingTool.Shared.Contracts.Debug.SoftTravelCheck CheckSoftTravel(string axisName, double targetPosition) =>
            AgingTool.Shared.Contracts.Debug.SoftTravelCheck.NotRecorded;

        public Task<AgingTool.Shared.Contracts.OperationResult> HomeAsync(string axisName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> SetZeroAsync(string axisName, bool persistAxisJson, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> ClearFaultAsync(string axisName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> ClearAllFaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> EnableAsync(string axisName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> JogStartAsync(string axisName, AgingTool.Shared.Contracts.Motion.JogDirection direction, double velocity, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> JogStopAsync(string axisName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> MoveRelativeAsync(string axisName, double distance, double velocity, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> MoveAbsoluteAsync(string axisName, double position, double velocity, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> CylinderExtendAsync(string cylinderName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> CylinderRetractAsync(string cylinderName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.OperationResult> WriteOutputAsync(string name, bool on, CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.OperationResult.Ok());

        public Task<AgingTool.Shared.Contracts.Debug.FindTravelResult> FindAxisTravelAsync(
            string axisName,
            double safetyDistance = AgingTool.Shared.Contracts.Debug.DebugDefaults.FindTravelSafetyDistance,
            double maxTravel = AgingTool.Shared.Contracts.Debug.DebugDefaults.FindTravelMaxDistance,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AgingTool.Shared.Contracts.Debug.FindTravelResult.Ok(0, 1));
    }

    private sealed class ProtectionWorld : IDisposable
    {
        private ProtectionWorld(
            FakeAuthService auth,
            FakeRegionNavigator regions,
            ContentNavigator navigator,
            RecordingDialogs dialogs,
            FakeShellWindows windows,
            FakeIdleTimeSource idle,
            ManualTimeProvider clock,
            FakeAgingEngine engine,
            FakeMachineBusyProbe busy,
            FakeOperationLog operationLog,
            ExitProtection protection,
            SessionCoordinator session)
        {
            Auth = auth;
            Regions = regions;
            Navigator = navigator;
            Dialogs = dialogs;
            Windows = windows;
            Idle = idle;
            Clock = clock;
            Engine = engine;
            Busy = busy;
            OperationLog = operationLog;
            Protection = protection;
            Session = session;
        }

        public FakeAuthService Auth { get; }

        public FakeRegionNavigator Regions { get; }

        public ContentNavigator Navigator { get; }

        public RecordingDialogs Dialogs { get; }

        public FakeShellWindows Windows { get; }

        public FakeIdleTimeSource Idle { get; }

        public ManualTimeProvider Clock { get; }

        public FakeAgingEngine Engine { get; }

        public FakeMachineBusyProbe Busy { get; }

        public FakeOperationLog OperationLog { get; }

        public ExitProtection Protection { get; }

        public SessionCoordinator Session { get; }

        public static ProtectionWorld Create()
        {
            var auth = new FakeAuthService();
            var regions = new FakeRegionNavigator();
            var navigator = new ContentNavigator(auth, regions);
            var dialogs = new RecordingDialogs { NextConfirmResult = ConfirmDialogPolicy.DefaultResult };
            var windows = new FakeShellWindows();
            var idle = new FakeIdleTimeSource();
            var probe = new FakeVisibleDialogProbe();
            var clock = new ManualTimeProvider();
            var engine = new FakeAgingEngine();
            var busy = new FakeMachineBusyProbe(engine);
            var log = new FakeOperationLog();
            var protection = new ExitProtection(engine, busy, dialogs, log, auth, clock);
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
            return new ProtectionWorld(
                auth, regions, navigator, dialogs, windows, idle, clock, engine, busy, log, protection, session);
        }

        public void SignInAndShowMain()
        {
            Auth.SignIn("admin", UserRole.Admin);
            Windows.ShowMain();
            Navigator.NavigateToDefault();
        }

        public void Dispose() => Session.StopIdleLock();
    }
}
