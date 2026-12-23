using AgingTool.Modules.Aging;
using AgingTool.Modules.Alarm;
using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Fakes;
using NSubstitute;
using Prism.Events;

namespace AgingTool.Tests.Unit;

public class AgingEngineTests
{
    [Fact(Timeout = 8000)]
    public async Task AC151_Start_is_rejected_outside_idle_stopped_or_faulted()
    {
        await using var world = await EngineWorld.ReadyAsync();
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);

        var again = await world.Engine.StartAsync();
        Assert.False(again.Success);
        Assert.Contains("不能", again.Message, StringComparison.Ordinal);

        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
    }

    [Fact(Timeout = 8000)]
    public async Task AC152_Stop_during_precheck_ends_stopped_and_never_runs()
    {
        await using var world = EngineWorld.Create();
        await world.WriteConfigAsync(world.CycleConfig());
        world.Motion.ConnectDelay = TimeSpan.FromMilliseconds(200);
        var seen = new List<AgingEngineState>();
        world.Engine.StateChanged += seen.Add;

        var start = world.Engine.StartAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Prechecking or AgingEngineState.Stopping);
        var stopped = await world.Engine.StopAsync();
        var startResult = await start;

        Assert.True(stopped.Success, stopped.Message);
        Assert.False(startResult.Success);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.DoesNotContain(AgingEngineState.Running, seen);
    }

    [Fact(Timeout = 8000)]
    public async Task AC161_Precheck_failure_faults_with_chinese_reason_and_start_failed_message()
    {
        await using var world = await EngineWorld.ReadyAsync(home: false);
        var started = await world.Engine.StartAsync();

        Assert.False(started.Success);
        Assert.Contains("未回零", started.Message, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal("启动失败", world.Engine.Current.Message);
        Assert.Contains(world.RunUpdates, update => update.State == AgingEngineState.Faulted && update.Message == "启动失败");
    }

    [Fact(Timeout = 8000)]
    public async Task AC162_DryRun_requires_connection_and_skips_enable_reset_motion_and_outputs()
    {
        await using var disconnected = EngineWorld.Create();
        await disconnected.WriteConfigAsync(disconnected.CycleConfig(dryRun: true));
        var dryDisconnected = await disconnected.Engine.StartAsync();
        Assert.False(dryDisconnected.Success);
        Assert.Contains("已连接", dryDisconnected.Message, StringComparison.Ordinal);

        await using var world = await EngineWorld.ReadyAsync();
        await world.WriteConfigAsync(world.CycleConfig(dryRun: true, withDo: true, withCylinder: true));
        world.Motion.ClearCalls();
        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Enable:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Cylinder:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Do:", StringComparison.Ordinal));
        Assert.True(world.Motion.Inner.IsConnected);
    }

    [Fact(Timeout = 8000)]
    public async Task AC163_Unhomed_moving_missing_safety_soft_travel_and_unknown_hardware_fail_precheck()
    {
        await using (var unhomed = await EngineWorld.ReadyAsync(home: false))
        {
            var result = await unhomed.Engine.StartAsync();
            Assert.False(result.Success);
            Assert.Contains("未回零", result.Message, StringComparison.Ordinal);
            Assert.Equal(AgingEngineState.Faulted, unhomed.Engine.State);
        }

        await using (var moving = await EngineWorld.ReadyAsync())
        {
            moving.Motion.Inner.SetAxisState("AbsAxis", moving: true);
            var result = await moving.Engine.StartAsync();
            Assert.False(result.Success);
            Assert.Contains("正在运动", result.Message, StringComparison.Ordinal);
        }

        await using (var safety = await EngineWorld.ReadyAsync())
        {
            safety.Motion.Inner.OverrideSafetyConfigWarning = true;
            safety.Motion.Inner.SafetyConfigWarningOverride = "安全输入缺失";
            var result = await safety.Engine.StartAsync();
            Assert.False(result.Success);
            Assert.Contains("安全输入缺失", result.Message, StringComparison.Ordinal);
        }

        await using (var travel = await EngineWorld.ReadyAsync())
        {
            travel.Travel["AbsAxis"] = new AxisTravel { Min = 0, Max = 1 };
            var config = travel.CycleConfig();
            config.Tasks[0].Axes[0].EndPos = 12;
            await travel.WriteConfigAsync(config);
            var result = await travel.Engine.StartAsync();
            Assert.False(result.Success);
            Assert.Contains("软行程", result.Message, StringComparison.Ordinal);
            Assert.Contains("AbsAxis", result.Message, StringComparison.Ordinal);
        }

        await using (var missing = await EngineWorld.ReadyAsync())
        {
            var config = missing.CycleConfig();
            config.Tasks[0].Axes[0].AxisGroup = "MissingGroup";
            await missing.WriteConfigAsync(config);
            var result = await missing.Engine.StartAsync();
            Assert.False(result.Success);
            Assert.Contains("轴组不存在", result.Message, StringComparison.Ordinal);
        }
    }

    [Fact(Timeout = 8000)]
    public async Task AC171_Steps_run_in_series_and_axes_in_one_step_overlap()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 1;
        config.Tasks =
        [
            world.AxisTask("第一步", ("AbsAxis", 0, 0, 8), ("EcAxis", 1, 0, 6)),
            world.AxisTask("第二步", ("PulseAxis", 2, 0, 4)),
        ];
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);

        var moves = world.Motion.MoveSpans;
        var firstAbs = moves.First(item => item.Axis == "AbsAxis");
        var firstEc = moves.First(item => item.Axis == "EcAxis");
        var firstPulse = moves.First(item => item.Axis == "PulseAxis");
        Assert.True(firstAbs.Start < firstEc.End && firstEc.Start < firstAbs.End);
        Assert.True(firstPulse.Start >= firstAbs.End && firstPulse.Start >= firstEc.End);
    }

    [Fact(Timeout = 8000)]
    public async Task AC172_MaxConsecutiveFailures_one_faults_on_the_first_action_failure()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.MaxConsecutiveFailures = 1;
        await world.WriteConfigAsync(config);
        world.Motion.FailNextMoves = 1;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Contains("失败", world.Engine.Current.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task AC173_Accuracy_out_of_tolerance_records_warning_and_keeps_running()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 2;
        config.AccuracyTolerance = 0.1;
        config.AccuracySampleInterval = 1;
        await world.WriteConfigAsync(config);
        world.Motion.EncoderOffset = 1.5;
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(40);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.Current.Stats.AccuracyFails > 0);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.Contains(world.Logs, entry => entry.Level == "Warning" && entry.Message.Contains("超差", StringComparison.Ordinal));

        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.True(world.Engine.Current.Stats.AccuracyFails > 0);
        Assert.True(world.Engine.Current.Stats.AccuracyChecks > 0);
    }

    [Fact(Timeout = 8000)]
    public async Task AC181_User_stop_closes_do_and_returns_finish_axes_to_start()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withDo: true);
        config.RepeatTimes = 20;
        config.Tasks[0].Axes[0].StartPos = 1;
        config.Tasks[0].Axes[0].EndPos = 9;
        config.Tasks[0].DoSignals[0].DelayMs = 30;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(40);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running && world.Motion.Inner.ReadDo("TriColorGreenLight") == true);
        var stopped = await world.Engine.StopAsync();
        Assert.True(stopped.Success, stopped.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Equal("用户停止", world.RunUpdates.Last(item => item.State == AgingEngineState.Stopping).Message);
        Assert.False(world.Motion.Inner.ReadDo("TriColorGreenLight"));
        Assert.Equal(1, world.Motion.Inner.GetAxisStatus("AbsAxis")!.CommandPosition);
    }

    [Fact(Timeout = 8000)]
    public async Task AC182_Abort_does_not_return_axes_to_start()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.Tasks[0].Axes[0].StartPos = 0;
        config.Tasks[0].Axes[0].EndPos = 10;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.MoveSpans.Count > 0);
        world.Motion.ClearCalls();
        var aborted = await world.Engine.AbortAsync("急停");
        Assert.True(aborted.Success, aborted.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal));
        Assert.Contains(world.Motion.Calls, call => call == "EStop");
    }

    [Fact(Timeout = 8000)]
    public async Task Consecutive_failure_breaker_trips_only_after_the_configured_limit()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 10;
        config.MaxConsecutiveFailures = 3;
        await world.WriteConfigAsync(config);
        world.Motion.FailNextMoves = 3;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.True(world.Engine.Current.CompletedCycles >= 2);
    }

    [Fact(Timeout = 8000)]
    public async Task Pause_and_resume_api_hold_the_run_and_duration_clock()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 8;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(50);

        Assert.False((await world.Engine.PauseAsync()).Success);
        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);

        Assert.True((await world.Engine.PauseAsync()).Success);
        Assert.Equal(AgingEngineState.Paused, world.Engine.State);
        Assert.Equal("用户暂停", world.Engine.Current.Message);
        await Task.Delay(150);
        var pausedCycles = world.Engine.Current.CompletedCycles;
        var pausedElapsed = world.Engine.Current.Elapsed;
        await Task.Delay(150);
        Assert.Equal(AgingEngineState.Paused, world.Engine.State);
        Assert.Equal(pausedCycles, world.Engine.Current.CompletedCycles);
        Assert.Equal(pausedElapsed, world.Engine.Current.Elapsed);

        Assert.True((await world.Engine.ResumeAsync()).Success);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
    }

    [Fact(Timeout = 8000)]
    public async Task Unconfirmed_decel_stop_skips_return_to_start()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.Tasks[0].Axes[0].StartPos = 0;
        config.Tasks[0].Axes[0].EndPos = 10;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);
        world.Motion.Inner.UnconfirmedStopAxes.Add("AbsAxis");

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Contains("未回起点", world.Engine.Current.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task Corrupt_axis_travel_blocks_start()
    {
        await using var world = await EngineWorld.ReadyAsync();
        world.TravelThrow = new InvalidDataException("软行程文件损坏。");
        var result = await world.Engine.StartAsync();
        Assert.False(result.Success);
        Assert.Contains("读取软行程失败", result.Message, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 6000)
    {
        var start = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - start > timeoutMs)
            {
                throw new TimeoutException("等待条件超时。");
            }

            await Task.Delay(15);
        }
    }

    private sealed class EngineWorld : IAsyncDisposable
    {
        private EngineWorld(string root)
        {
            Root = root;
            Events = new EventAggregator();
            InnerMotion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection());
            Motion = new ScriptedMotion(InnerMotion);
            AgingEngine? engine = null;
            Store = new BurnInConfigStore(() => engine?.State ?? AgingEngineState.Idle, root);
            Alarms = new AlarmService(Events);
            Auth = Substitute.For<IAuthService>();
            Auth.Current.Returns(new AccountInfo { UserName = "admin", Role = UserRole.Admin });
            Engine = engine = new AgingEngine(Store, new BurnInConfigValidator(), Motion, new MemoryTravel(this), Alarms, Auth, Events);
            Events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Subscribe(
                payload => RunUpdates.Add(payload.Run.Copy()),
                ThreadOption.PublisherThread,
                keepSubscriberReferenceAlive: true);
            Engine.RunLog += Logs.Add;
        }

        public string Root { get; }

        public EventAggregator Events { get; }

        public FakeMotionAdapter InnerMotion { get; }

        public ScriptedMotion Motion { get; }

        public BurnInConfigStore Store { get; }

        public AlarmService Alarms { get; }

        public IAuthService Auth { get; }

        public AgingEngine Engine { get; }

        public Dictionary<string, AxisTravel> Travel { get; } = new(StringComparer.Ordinal);

        public Exception? TravelThrow { get; set; }

        public List<AgingRunData> RunUpdates { get; } = [];

        public List<RunEvent> Logs { get; } = [];

        public static EngineWorld Create() =>
            new(Directory.CreateTempSubdirectory("agingtool-engine-").FullName);

        public static async Task<EngineWorld> ReadyAsync(bool home = true)
        {
            var world = Create();
            Assert.True((await world.Motion.ConnectAsync()).Success);
            if (home)
            {
                foreach (var axis in world.Motion.Config.Axes)
                {
                    Assert.True((await world.Motion.HomeAxisAsync(axis.Name)).Success);
                }
            }

            await world.WriteConfigAsync(world.CycleConfig());
            world.Motion.ClearCalls();
            return world;
        }

        public BurnInConfig CycleConfig(bool dryRun = false, bool withDo = false, bool withCylinder = false)
        {
            var task = AxisTask("往复", ("AbsAxis", 0, 0, 5));
            if (withDo)
            {
                task.DoSignals.Add(new BurnInDoSignal { DoName = "TriColorGreenLight", Enabled = true, DelayMs = 1 });
            }

            if (withCylinder)
            {
                task.Cylinders.Add(new BurnInCylinder { CylinderName = "Clamp", Enabled = true, DelayMs = 1 });
            }

            return new BurnInConfig
            {
                RepeatTimes = 1,
                RunMode = RunMode.Cycle,
                DryRun = dryRun,
                MaxConsecutiveFailures = 1,
                Tasks = [task],
            };
        }

        public BurnInTask AxisTask(string name, params (string Axis, int Index, double Start, double End)[] axes) =>
            new()
            {
                TaskName = name,
                Enabled = true,
                Axes = axes.Select(item => new BurnInAxis
                {
                    AxisGroup = "Carrier",
                    AxisIndex = item.Index,
                    AxisName = item.Axis,
                    StartPos = item.Start,
                    EndPos = item.End,
                    SafePos = item.Start,
                    SpeedName = "Move",
                    Enabled = true,
                }).ToList(),
            };

        public async Task WriteConfigAsync(BurnInConfig config)
        {
            var path = AppPaths.Combine(Root, AppPaths.BurnInConfigFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            var saved = await Store.SaveAsync(config);
            Assert.True(saved.Success, saved.Message);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (Engine.State is AgingEngineState.Prechecking or AgingEngineState.Running or AgingEngineState.Paused or AgingEngineState.Stopping)
                {
                    await Engine.AbortAsync("测试结束");
                }
            }
            catch (Exception)
            {
            }

            Directory.Delete(Root, recursive: true);
        }

        private sealed class MemoryTravel(EngineWorld world) : IAxisTravelStore
        {
            public IReadOnlyDictionary<string, AxisTravel> Load()
            {
                if (world.TravelThrow is not null)
                {
                    throw world.TravelThrow;
                }

                return world.Travel;
            }

            public Task<OperationResult> SaveAxisAsync(
                string axisName,
                AxisTravel travel,
                CancellationToken cancellationToken = default) =>
                Task.FromResult(OperationResult.Ok());
        }
    }

    private sealed class ScriptedMotion(FakeMotionAdapter inner) : IMotionAdapter
    {
        private readonly object _gate = new();
        private int _activeMoves;
        private int _maxConcurrentMoves;

        public FakeMotionAdapter Inner { get; } = inner;

        public TimeSpan MoveDelay { get; set; }

        public TimeSpan ConnectDelay { get; set; }

        public int FailNextMoves { get; set; }

        public double EncoderOffset { get; set; }

        public List<string> Calls { get; } = [];

        public List<MoveSpan> MoveSpans { get; } = [];

        public int MaxConcurrentMoves => _maxConcurrentMoves;

        public MotionConnectionState ConnectionState => Inner.ConnectionState;

        public bool IsConnected => Inner.IsConnected;

        public string? LastError => Inner.LastError;

        public string? SafetyConfigWarning => Inner.SafetyConfigWarning;

        public MotionConfigProjection Config => Inner.Config;

        public event Action<MotionConnectionState>? ConnectionStateChanged
        {
            add => Inner.ConnectionStateChanged += value;
            remove => Inner.ConnectionStateChanged -= value;
        }

        public void ClearCalls()
        {
            lock (_gate)
            {
                Calls.Clear();
                MoveSpans.Clear();
            }
        }

        public async Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default)
        {
            Record("Connect");
            if (ConnectDelay > TimeSpan.Zero)
            {
                await Task.Delay(ConnectDelay, cancellationToken).ConfigureAwait(false);
            }

            return await Inner.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }

        public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
            Inner.DisconnectAsync(cancellationToken);

        public Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default) =>
            Inner.ResetAsync(cancellationToken);

        public void PulseHeartbeat() => Inner.PulseHeartbeat();

        public AxisStatus? GetAxisStatus(string axisName)
        {
            var status = Inner.GetAxisStatus(axisName);
            if (status is null || EncoderOffset == 0)
            {
                return status;
            }

            return status with { EncoderPosition = status.EncoderPosition + EncoderOffset };
        }

        public IReadOnlyList<AxisStatus> ReadAxisStatuses() => Inner.ReadAxisStatuses();

        public string? GetAxisError(string axisName) => Inner.GetAxisError(axisName);

        public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default) =>
            Inner.ClearAxisAlarmAsync(axisName, cancellationToken);

        public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default)
        {
            Record("Enable:" + axisName);
            return Inner.EnableAxisAsync(axisName, cancellationToken);
        }

        public Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
            Inner.HomeAxisAsync(axisName, cancellationToken);

        public Task<OperationResult> HomeAxesAsync(IReadOnlyList<string> axisNames, CancellationToken cancellationToken = default) =>
            Inner.HomeAxesAsync(axisNames, cancellationToken);

        public Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default) =>
            Inner.HomeGroupAsync(axisGroup, cancellationToken);

        public bool IsAxisHomed(string axisName) => Inner.IsAxisHomed(axisName);

        public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default) =>
            Inner.ClearAxisPosition(axisName, cancellationToken);

        public Task<OperationResult> SetAxisZeroAsync(string axisName, bool persistAxisJson, CancellationToken cancellationToken = default) =>
            Inner.SetAxisZeroAsync(axisName, persistAxisJson, cancellationToken);

        public async Task<OperationResult> MoveAbsoluteAsync(
            string axisName,
            double position,
            string speedName,
            bool waitForInPosition,
            CancellationToken cancellationToken = default)
        {
            Record("Move:" + axisName + ":" + position);
            var started = DateTime.UtcNow;
            var now = Interlocked.Increment(ref _activeMoves);
            lock (_gate)
            {
                if (now > _maxConcurrentMoves)
                {
                    _maxConcurrentMoves = now;
                }
            }

            try
            {
                if (FailNextMoves > 0)
                {
                    FailNextMoves--;
                    return OperationResult.Fail($"轴 {axisName} 运动失败。");
                }

                if (MoveDelay > TimeSpan.Zero)
                {
                    await Task.Delay(MoveDelay, cancellationToken).ConfigureAwait(false);
                }

                var result = await Inner.MoveAbsoluteAsync(axisName, position, speedName, waitForInPosition, cancellationToken)
                    .ConfigureAwait(false);
                lock (_gate)
                {
                    MoveSpans.Add(new MoveSpan(axisName, position, started, DateTime.UtcNow));
                }

                return result;
            }
            finally
            {
                Interlocked.Decrement(ref _activeMoves);
            }
        }

        public Task<OperationResult> MoveAbsoluteAtVelocityAsync(string axisName, double position, double velocity, bool waitForInPosition, CancellationToken cancellationToken = default) =>
            Inner.MoveAbsoluteAtVelocityAsync(axisName, position, velocity, waitForInPosition, cancellationToken);

        public Task<OperationResult> MoveRelativeAtVelocityAsync(string axisName, double distance, double velocity, bool waitForInPosition, CancellationToken cancellationToken = default) =>
            Inner.MoveRelativeAtVelocityAsync(axisName, distance, velocity, waitForInPosition, cancellationToken);

        public Task<OperationResult> JogAsync(string axisName, JogDirection direction, double velocity, CancellationToken cancellationToken = default) =>
            Inner.JogAsync(axisName, direction, velocity, cancellationToken);

        public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
            Inner.StopAxisAsync(axisName, cancellationToken);

        public Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default)
        {
            Record("StopAll");
            return Inner.StopAllAxesAsync(cancellationToken);
        }

        public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default)
        {
            Record("EStop");
            return Inner.EmergencyStopAllAsync(cancellationToken);
        }

        public CylinderStatus? GetCylinderStatus(string cylinderName) => Inner.GetCylinderStatus(cylinderName);

        public IReadOnlyList<CylinderStatus> ReadCylinderStatuses() => Inner.ReadCylinderStatuses();

        public string? GetCylinderError(string cylinderName) => Inner.GetCylinderError(cylinderName);

        public Task<OperationResult> CylinderExtendAsync(string cylinderName, bool waitForSensor, CancellationToken cancellationToken = default)
        {
            Record("Cylinder:" + cylinderName);
            return Inner.CylinderExtendAsync(cylinderName, waitForSensor, cancellationToken);
        }

        public Task<OperationResult> CylinderRetractAsync(string cylinderName, bool waitForSensor, CancellationToken cancellationToken = default)
        {
            Record("Cylinder:" + cylinderName);
            return Inner.CylinderRetractAsync(cylinderName, waitForSensor, cancellationToken);
        }

        public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default)
        {
            Record("Cylinder:" + cylinderName);
            return Inner.CylinderActAsync(cylinderName, cancellationToken);
        }

        public Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default) =>
            Inner.CylindersOff(cancellationToken);

        public Task<OperationResult> SearchLimitAsync(string axisName, double safetyDistance, double maxTravel, CancellationToken cancellationToken = default) =>
            Inner.SearchLimitAsync(axisName, safetyDistance, maxTravel, cancellationToken);

        public SafetySample ReadSafetySample() => Inner.ReadSafetySample();

        public bool? ReadDi(string name) => Inner.ReadDi(name);

        public bool? ReadDo(string name) => Inner.ReadDo(name);

        public IReadOnlyList<IoSample> ReadDigitalInputs() => Inner.ReadDigitalInputs();

        public IReadOnlyList<IoSample> ReadDigitalOutputs() => Inner.ReadDigitalOutputs();

        public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default)
        {
            Record("Do:" + name + ":" + value);
            return Inner.WriteDoAsync(name, value, cancellationToken);
        }

        private void Record(string call)
        {
            lock (_gate)
            {
                Calls.Add(call);
            }
        }
    }

    private sealed record MoveSpan(string Axis, double Position, DateTime Start, DateTime End);
}
