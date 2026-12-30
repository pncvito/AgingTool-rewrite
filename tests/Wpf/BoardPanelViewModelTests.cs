using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class BoardPanelViewModelTests
{
    [Theory]
    [InlineData(MotionConnectionState.Disconnected, "未连接")]
    [InlineData(MotionConnectionState.Connecting, "连接中")]
    [InlineData(MotionConnectionState.Connected, "已连接")]
    [InlineData(MotionConnectionState.Resetting, "复位中")]
    [InlineData(MotionConnectionState.Failed, "未连接")]
    public void Sidebar_and_titlebar_show_each_connection_state(MotionConnectionState state, string expected)
    {
        using var harness = Harness.Create();
        harness.Motion.SetConnectionState(state);

        Assert.Equal(expected, harness.Board.ConnectionStatus);
        Assert.Equal(expected, harness.Shell.BoardStatusText);
    }

    [Fact]
    public void Missing_safety_input_is_appended_on_sidebar_and_titlebar()
    {
        using var harness = Harness.Create();
        harness.Motion.SafetyConfigWarning = "安全输入缺失";
        harness.Motion.SetConnectionState(MotionConnectionState.Connected);

        Assert.Equal("已连接（安全输入缺失）", harness.Board.ConnectionStatus);
        Assert.Equal("已连接（安全输入缺失）", harness.Shell.BoardStatusText);
        Assert.Contains("安全输入配置不完整", harness.Board.StatusDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void Failed_or_disconnected_shows_the_reason()
    {
        using var harness = Harness.Create();
        harness.Motion.LastError = "打开板卡失败，错误码 3。";
        harness.Motion.SetConnectionState(MotionConnectionState.Failed);

        Assert.Equal("未连接", harness.Board.ConnectionStatus);
        Assert.Equal("未连接", harness.Shell.BoardStatusText);
        Assert.Contains("打开板卡失败，错误码 3。", harness.Board.StatusDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void Sidebar_shows_loaded_config_even_when_disconnected()
    {
        using var harness = Harness.Create();
        harness.Motion.Config = new MotionConfigProjection
        {
            Machine = new MachineInfo
            {
                MachineId = "M1",
                Name = "一线机台",
                ControllerType = "McBAC632E",
            },
            IsDoorEnable = true,
            IsGratingEnable = false,
            Axes = [new AxisInfo { Name = "X" }, new AxisInfo { Name = "Y" }],
        };
        harness.Board.OnViewLoaded();

        Assert.Equal("一线机台（M1）", harness.Board.Machine);
        Assert.Equal("McBAC632E", harness.Board.Board);
        Assert.Equal("2", harness.Board.AxisCount);
        Assert.Equal("安全门检测：启用，光栅检测：未启用", harness.Board.SafetyOptions);
    }

    [Fact]
    public async Task Reconnect_connects_and_syncs_titlebar()
    {
        using var harness = Harness.Create();
        Assert.True(harness.Board.ReconnectCommand.CanExecute());

        await harness.Board.ReconnectAsync();

        Assert.Equal(1, harness.Motion.ConnectCalls);
        Assert.Equal("已连接", harness.Board.ConnectionStatus);
        Assert.Equal("已连接", harness.Shell.BoardStatusText);
        Assert.Contains(harness.Log.Recorded, entry => entry.Action == "连接板卡" && entry.Success);
    }

    [Fact]
    public async Task Reset_runs_when_idle_and_connected_and_sets_resetting_state()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        var seen = new List<MotionConnectionState>();
        harness.Motion.ConnectionStateChanged += seen.Add;
        harness.Motion.ResetHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reset = harness.Board.ResetAsync();
        await WaitUntilAsync(() => harness.Motion.ConnectionState == MotionConnectionState.Resetting);
        Assert.Equal(MotionConnectionState.Resetting, harness.Hardware.State);
        Assert.False(harness.Motion.IsConnected);
        Assert.Equal("复位中", harness.Shell.BoardStatusText);

        harness.Motion.ResetHold.SetResult();
        await reset;

        Assert.Equal(1, harness.Motion.ResetCalls);
        Assert.Contains(MotionConnectionState.Resetting, seen);
        Assert.Equal("已连接", harness.Board.ConnectionStatus);
        Assert.Contains(harness.Log.Recorded, entry => entry.Action == "复位板卡" && entry.Success);
    }

    [Fact]
    public async Task Reset_stays_resetting_while_adapter_reconnects_internally()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.ResetHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reset = harness.Hardware.ResetBoardAsync();
        await WaitUntilAsync(() => harness.Motion.ConnectionState == MotionConnectionState.Resetting);

        foreach (var adapterState in new[]
                 {
                     MotionConnectionState.Resetting,
                     MotionConnectionState.Disconnected,
                     MotionConnectionState.Connecting,
                 })
        {
            harness.Motion.SetConnectionState(adapterState);
            Assert.Equal(MotionConnectionState.Resetting, harness.Hardware.State);
            Assert.Equal("复位中", harness.Board.ConnectionStatus);
            Assert.Equal("复位中", harness.Shell.BoardStatusText);
        }

        harness.Motion.ResetHold.SetResult();
        harness.Motion.SetConnectionState(MotionConnectionState.Connected);
        await reset;
        Assert.Equal(MotionConnectionState.Connected, harness.Hardware.State);
    }

    [Theory]
    [InlineData(AgingEngineState.Prechecking)]
    [InlineData(AgingEngineState.Running)]
    [InlineData(AgingEngineState.Paused)]
    [InlineData(AgingEngineState.Stopping)]
    public async Task Reset_is_forbidden_while_aging_is_active(AgingEngineState state)
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Engine.SetState(state);

        Assert.False(harness.Board.ResetCommand.CanExecute());
        await harness.Board.ResetAsync();

        Assert.Equal(0, harness.Motion.ResetCalls);
        Assert.Contains(harness.Toasts.Shown, item => item.Message.Contains("老化进行中", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reset_and_reconnect_are_rejected_while_homing_or_finding_travel()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Engine.IsHoming = true;
        Assert.False((await harness.Hardware.ResetBoardAsync()).Ok);
        Assert.Equal(0, harness.Motion.ResetCalls);

        harness.Engine.IsHoming = false;
        harness.Debug.IsFindingTravel = true;
        harness.Motion.SetConnectionState(MotionConnectionState.Disconnected);
        await harness.Hardware.ConnectAsync();
        Assert.Equal(0, harness.Motion.ConnectCalls);
        Assert.Contains(harness.Log.Recorded, entry => entry.Success == false);
    }

    [Fact]
    public void Gate_blocks_start_home_find_and_connect_while_resetting()
    {
        var gate = new BoardOperationGate();
        Assert.True(gate.TryEnter(BoardOperation.Resetting));

        Assert.False(gate.TryEnter(BoardOperation.StartingAging));
        Assert.False(gate.TryEnter(BoardOperation.Homing));
        Assert.False(gate.TryEnter(BoardOperation.LimitSearch));
        Assert.False(gate.TryEnter(BoardOperation.Connecting));

        gate.Exit(BoardOperation.Resetting);
        Assert.True(gate.TryEnter(BoardOperation.StartingAging));
    }

    [Fact]
    public async Task Auto_connect_runs_only_when_auto_open_is_true()
    {
        using var open = Harness.Create();
        open.Motion.AutoOpen = true;
        await open.Hardware.ConnectOnStartupAsync();
        Assert.Equal(1, open.Motion.ConnectCalls);

        using var skipped = Harness.Create();
        skipped.Motion.AutoOpen = false;
        await skipped.Hardware.ConnectOnStartupAsync();
        Assert.Equal(0, skipped.Motion.ConnectCalls);
        Assert.Contains("AutoOpen=false", skipped.Hardware.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancel_and_wait_stops_in_flight_reset()
    {
        using var harness = Harness.Create();
        harness.Motion.Connect();
        harness.Motion.ResetHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var reset = harness.Hardware.ResetBoardAsync();
        await WaitUntilAsync(() => harness.Motion.ConnectionState == MotionConnectionState.Resetting);

        await harness.Hardware.CancelAndWaitResetAsync();
        var result = await reset;

        Assert.False(result.Ok);
        Assert.NotEqual(MotionConnectionState.Resetting, harness.Hardware.State);
        Assert.True(harness.Motion.CancelResetCalls > 0);
    }

    [Fact]
    public void Background_state_change_waits_for_ui_dispatch()
    {
        var pending = new List<Action>();
        using var harness = Harness.Create(pending.Add);
        pending.Clear();

        var thread = new Thread(() => harness.Motion.SetConnectionState(MotionConnectionState.Connected));
        thread.Start();
        thread.Join();

        Assert.Equal("未连接", harness.Board.ConnectionStatus);
        Assert.NotEmpty(pending);
        foreach (var action in pending)
        {
            action();
        }

        Assert.Equal("已连接", harness.Board.ConnectionStatus);
        Assert.Equal("已连接", harness.Shell.BoardStatusText);
    }

    [Fact]
    public void Dispose_and_unload_unsubscribe_from_backend_events()
    {
        using var harness = Harness.Create();
        harness.Board.OnViewUnloaded();
        harness.Motion.SetConnectionState(MotionConnectionState.Connecting);
        Assert.Equal("未连接", harness.Board.ConnectionStatus);

        harness.Board.OnViewLoaded();
        Assert.Equal("连接中", harness.Board.ConnectionStatus);

        harness.Board.Dispose();
        harness.Shell.Dispose();
        harness.Motion.SetConnectionState(MotionConnectionState.Connected);
        Assert.Equal("连接中", harness.Board.ConnectionStatus);
        Assert.Equal("连接中", harness.Shell.BoardStatusText);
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

    private sealed class Harness : IDisposable
    {
        private Harness(
            BoardPanelViewModel board,
            MainWindowViewModel shell,
            HardwareConnectionService hardware,
            FakeMotionAdapter motion,
            FakeAgingEngine engine,
            FakeDebugService debug,
            FakeToastService toasts,
            FakeOperationLog log)
        {
            Board = board;
            Shell = shell;
            Hardware = hardware;
            Motion = motion;
            Engine = engine;
            Debug = debug;
            Toasts = toasts;
            Log = log;
        }

        public BoardPanelViewModel Board { get; }
        public MainWindowViewModel Shell { get; }
        public HardwareConnectionService Hardware { get; }
        public FakeMotionAdapter Motion { get; }
        public FakeAgingEngine Engine { get; }
        public FakeDebugService Debug { get; }
        public FakeToastService Toasts { get; }
        public FakeOperationLog Log { get; }

        public static Harness Create(Action<Action>? dispatch = null)
        {
            dispatch ??= action => action();
            var motion = new FakeMotionAdapter();
            var engine = new FakeAgingEngine();
            var debug = new FakeDebugService();
            var gate = new BoardOperationGate();
            var log = new FakeOperationLog();
            var hardware = new HardwareConnectionService(motion, engine, debug, gate, log, Path.GetTempPath());
            var toasts = new FakeToastService();
            var board = new BoardPanelViewModel(hardware, engine, motion, toasts, dispatch);
            var auth = new FakeAuthService();
            auth.SignIn("admin", AgingTool.Shared.Contracts.Auth.UserRole.Admin);
            var navigator = new ContentNavigator(auth, new FakeRegionNavigator());
            var shellToasts = new ToastService();
            var shell = new MainWindowViewModel(
                auth,
                navigator,
                new RecordingDialogs(),
                shellToasts,
                new ToastHostViewModel(shellToasts),
                dispatch,
                hardware: hardware);
            return new Harness(board, shell, hardware, motion, engine, debug, toasts, log);
        }

        public void Dispose()
        {
            Board.Dispose();
            Shell.Dispose();
        }
    }
}
