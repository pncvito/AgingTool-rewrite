using System.IO;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Kernel;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class ShutdownCleanupTests
{
    [Fact]
    public async Task Idle_exit_stops_aging_estops_and_disconnects_when_connected()
    {
        await using var world = await CleanupWorld.CreateAsync(connected: true);

        await world.Cleanup.RunAsync();

        Assert.Equal(1, world.Engine.StopCalls);
        Assert.Equal(1, world.Motion.EmergencyStopCalls);
        Assert.Equal(1, world.Motion.DisconnectCalls);
        Assert.False(world.Motion.IsConnected);
        Assert.True(world.HardwarePrevented);
        Assert.Equal(1, world.Engine.PreventStartCalls);
        var started = await world.Engine.StartAsync();
        Assert.False(started.Success);
        Assert.Contains("退出", started.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disconnected_exit_still_stops_aging_and_attempts_disconnect_without_requiring_estop()
    {
        await using var world = await CleanupWorld.CreateAsync(connected: false);

        await world.Cleanup.RunAsync();

        Assert.Equal(1, world.Engine.StopCalls);
        Assert.Equal(0, world.Motion.EmergencyStopCalls);
        Assert.Equal(1, world.Motion.DisconnectCalls);
    }

    [Fact]
    public async Task Hung_aging_stop_is_bounded_and_cleanup_still_disconnects()
    {
        await using var world = await CleanupWorld.CreateAsync(
            connected: true,
            agingStopWait: TimeSpan.FromMilliseconds(50));
        world.Engine.StopGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var started = DateTime.UtcNow;
        await world.Cleanup.RunAsync();
        var elapsed = DateTime.UtcNow - started;

        Assert.True(elapsed < TimeSpan.FromSeconds(5), elapsed.ToString());
        Assert.Equal(1, world.Engine.StopCalls);
        Assert.Equal(1, world.Motion.DisconnectCalls);
        world.Engine.StopGate.TrySetResult();
    }

    [Fact]
    public async Task Cleanup_runs_off_the_caller_synchronization_context()
    {
        await using var world = await CleanupWorld.CreateAsync(connected: true);
        var caller = Environment.CurrentManagedThreadId;
        var ranOn = 0;
        world.Engine.StopGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanup = world.Cleanup.RunAsync();
        await WaitUntilAsync(() => world.Engine.StopCalls == 1);
        ranOn = world.Engine.LastStopThreadId;
        world.Engine.StopGate.TrySetResult();
        await cleanup;

        Assert.NotEqual(0, ranOn);
        Assert.NotEqual(caller, ranOn);
    }

    [Fact]
    public void App_exit_and_session_end_share_the_same_cleanup_and_installer_script_pauses()
    {
        var root = RepoRoot();
        var app = File.ReadAllText(Path.Combine(root, "src", "AgingTool.App", "App.xaml.cs"));
        Assert.Contains("WaitForShutdownCleanup", app, StringComparison.Ordinal);
        Assert.Contains("OnSessionEnding", app, StringComparison.Ordinal);
        Assert.Contains("OnExit", app, StringComparison.Ordinal);
        Assert.DoesNotContain("EmergencyStopAllAsync", File.ReadAllText(Path.Combine(root, "src", "AgingTool.App", "Views", "MainWindow.xaml")), StringComparison.Ordinal);

        var bat = File.ReadAllText(Path.Combine(root, "build", "生成安装包.bat"));
        Assert.Contains("pause", bat, StringComparison.OrdinalIgnoreCase);
        var pauseCount = 0;
        foreach (var line in bat.Split('\n'))
        {
            if (line.Trim().Equals("pause", StringComparison.OrdinalIgnoreCase))
            {
                pauseCount++;
            }
        }

        Assert.Equal(2, pauseCount);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("等待退出清理超时。");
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

    private sealed class CleanupWorld : IAsyncDisposable
    {
        private CleanupWorld(
            HardwareConnectionService hardware,
            FakeAgingEngine engine,
            FakeMotionAdapter motion,
            FakeDebugService debug,
            BackgroundServiceOrchestrator orchestrator,
            ShutdownCleanup cleanup)
        {
            Hardware = hardware;
            Engine = engine;
            Motion = motion;
            Debug = debug;
            Orchestrator = orchestrator;
            Cleanup = cleanup;
        }

        public HardwareConnectionService Hardware { get; }

        public FakeAgingEngine Engine { get; }

        public FakeMotionAdapter Motion { get; }

        public FakeDebugService Debug { get; }

        public BackgroundServiceOrchestrator Orchestrator { get; }

        public ShutdownCleanup Cleanup { get; }

        public bool HardwarePrevented => !Hardware.CanReconnect && !Hardware.CanReset;

        public static async Task<CleanupWorld> CreateAsync(
            bool connected,
            TimeSpan? agingStopWait = null)
        {
            var motion = new FakeMotionAdapter();
            if (connected)
            {
                motion.Connect();
            }

            var engine = new FakeAgingEngine();
            var debug = new FakeDebugService();
            var hardware = new HardwareConnectionService(
                motion,
                engine,
                debug,
                new BoardOperationGate());
            var orchestrator = new BackgroundServiceOrchestrator();
            await orchestrator.StartAsync();
            var cleanup = new ShutdownCleanup(
                hardware,
                engine,
                motion,
                orchestrator,
                agingStopWait: agingStopWait,
                hostStopWait: TimeSpan.FromSeconds(2),
                motionCommandWait: TimeSpan.FromSeconds(2));
            return new CleanupWorld(hardware, engine, motion, debug, orchestrator, cleanup);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Orchestrator.StopAsync();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}
