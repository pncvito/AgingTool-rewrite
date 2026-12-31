using System.Linq;
using AgingTool.Modules.Aging;
using AgingTool.Modules.Alarm;
using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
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

    [Fact]
    public async Task Prevent_start_on_exit_refuses_aging_start_and_home()
    {
        await using var world = await EngineWorld.ReadyAsync();
        world.Engine.PreventStartOnExit();

        var started = await world.Engine.StartAsync();
        var homed = await world.Engine.HomeAgingAxesAsync();

        Assert.False(started.Success);
        Assert.Contains("退出", started.Message, StringComparison.Ordinal);
        Assert.False(homed.Success);
        Assert.Contains("退出", homed.Message, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Idle, world.Engine.State);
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
    public async Task Top_level_mutex_groups_serialize_axes_and_inherit_safe_axes()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 1;
        var task = world.AxisTask("互斥", ("AbsAxis", 0, 0, 8), ("EcAxis", 1, 0, 6));
        task.SafeAxes.Add(new BurnInAxis
        {
            AxisGroup = "Carrier",
            AxisIndex = 2,
            AxisName = "PulseAxis",
            StartPos = 0,
            EndPos = 0,
            SafePos = 3,
            SpeedName = "Move",
            Enabled = true,
        });
        config.Tasks = [task];
        config.MutexGroups =
        [
            new BurnInMutexGroup
            {
                GroupName = "Table",
                Axes =
                [
                    new BurnInAxis { AxisGroup = "Carrier", AxisIndex = 0, AxisName = "AbsAxis" },
                    new BurnInAxis { AxisGroup = "Carrier", AxisIndex = 1, AxisName = "EcAxis" },
                ],
            },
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
        Assert.True(firstAbs.End <= firstEc.Start || firstEc.End <= firstAbs.Start);
        Assert.Equal(1, world.Motion.MaxConcurrentMoves);
        Assert.True(moves.Count(item => item.Axis == "PulseAxis" && item.Position == 3) >= 2);
    }

    [Fact(Timeout = 8000)]
    public async Task Axis_level_mutex_group_runs_as_its_own_step_after_remaining_work()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 1;
        var task = world.AxisTask("混合", ("AbsAxis", 0, 0, 8), ("EcAxis", 1, 0, 6));
        task.Axes[1].MutexGroup = "Table";
        config.Tasks = [task];
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);

        var firstAbs = world.Motion.MoveSpans.First(item => item.Axis == "AbsAxis");
        var firstEc = world.Motion.MoveSpans.First(item => item.Axis == "EcAxis");
        Assert.True(firstEc.Start >= firstAbs.End);
        Assert.Equal(1, world.Motion.MaxConcurrentMoves);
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
        Assert.Equal(0, world.Engine.Current.CompletedCycles);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.False(world.Alarms.IsActive(AlarmCode.PrecheckFailed));
    }

    [Fact(Timeout = 8000)]
    public async Task AC173_Accuracy_out_of_tolerance_records_warning_and_keeps_running()
    {
        var projection = EngineWorld.WithEncoder("AbsAxis");
        await using var world = await EngineWorld.ReadyAsync(projection: projection);
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.AccuracyTolerance = 0.1;
        config.AccuracySampleInterval = 1;
        await world.WriteConfigAsync(config);
        world.Motion.EncoderOffset = 1.5;
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(40);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.Current.Stats.AccuracyFails > 0);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
        Assert.Contains(
            world.SnapshotLogs(),
            entry => entry.Level == "Warning" && entry.Message.Contains("超差", StringComparison.Ordinal));

        Assert.True((await world.Engine.StopAsync()).Success);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.True(world.Engine.Current.Stats.AccuracyFails > 0);
        Assert.True(world.Engine.Current.Stats.AccuracyChecks > 0);
    }

    [Fact(Timeout = 8000)]
    public async Task Accuracy_sampling_uses_command_position_when_the_axis_has_no_encoder()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 1;
        config.AccuracyTolerance = 0.1;
        config.AccuracySampleInterval = 1;
        config.Tasks = [world.AxisTask("脉冲", ("PulseAxis", 2, 0, 5))];
        await world.WriteConfigAsync(config);
        world.Motion.EncoderOffset = 1.5;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.True(world.Engine.Current.Stats.AccuracyChecks > 0);
        Assert.Equal(0, world.Engine.Current.Stats.AccuracyFails);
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
        world.Motion.MoveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.ClearCalls();
        var aborted = await world.Engine.AbortAsync("急停");
        world.Motion.MoveHold.TrySetResult();
        Assert.True(aborted.Success, aborted.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal));
        Assert.Contains(world.Motion.Calls, call => call == "StopAll");
        Assert.DoesNotContain(world.Motion.Calls, call => call == "EStop");
    }

    [Fact(Timeout = 8000)]
    public async Task Abort_during_stop_wrap_up_skips_finish_moves_and_keeps_abort_reason()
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
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);

        world.Motion.MoveHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stop = world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State == AgingEngineState.Stopping);
        await WaitUntil(() => world.Motion.Calls.Contains("StopAll"));
        world.Motion.ClearCalls();
        var aborted = await world.Engine.AbortAsync("急停");
        world.Motion.MoveHold.TrySetResult();
        await stop;

        Assert.True(aborted.Success, aborted.Message);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal("急停", world.Engine.Current.Message);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal) && call.EndsWith(":0", StringComparison.Ordinal));
    }

    [Fact(Timeout = 8000)]
    public async Task Stop_and_abort_during_second_run_precheck_wait_for_terminal_state()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var first = await world.Engine.StartAsync();
        Assert.True(first.Success, first.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);

        Assert.True((await world.Motion.DisconnectAsync()).Success);
        world.Motion.ConnectDelay = TimeSpan.FromMilliseconds(250);

        var startStop = world.Engine.StartAsync();
        await WaitUntil(() => world.Engine.State == AgingEngineState.Prechecking);
        var stopped = await world.Engine.StopAsync();
        Assert.True(stopped.Success, stopped.Message);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.False((await startStop).Success);

        Assert.True((await world.Motion.ConnectAsync()).Success);
        foreach (var axis in world.Motion.Config.Axes)
        {
            Assert.True((await world.Motion.HomeAxisAsync(axis.Name)).Success);
        }

        Assert.True((await world.Motion.DisconnectAsync()).Success);
        var startAbort = world.Engine.StartAsync();
        await WaitUntil(() => world.Engine.State == AgingEngineState.Prechecking);
        var aborted = await world.Engine.AbortAsync("急停");
        Assert.True(aborted.Success, aborted.Message);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal("急停", world.Engine.Current.Message);
        await startAbort;
    }

    [Fact(Timeout = 8000)]
    public async Task Soft_travel_checks_only_the_positions_each_axis_role_moves_to()
    {
        await using (var safeOnly = await EngineWorld.ReadyAsync())
        {
            safeOnly.Travel["PulseAxis"] = new AxisTravel { Min = 2, Max = 10 };
            var config = safeOnly.CycleConfig();
            config.EndStep = [];
            config.Tasks[0].SafeAxes.Add(new BurnInAxis
            {
                AxisGroup = "Carrier",
                AxisIndex = 2,
                AxisName = "PulseAxis",
                StartPos = 0,
                EndPos = 0,
                SafePos = 3,
                SpeedName = "Move",
                Enabled = true,
            });
            await safeOnly.WriteConfigAsync(config);
            var started = await safeOnly.Engine.StartAsync();
            Assert.True(started.Success, started.Message);
            await WaitUntil(() => safeOnly.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
            Assert.Equal(AgingEngineState.Stopped, safeOnly.Engine.State);
        }

        await using (var unusedSafe = await EngineWorld.ReadyAsync())
        {
            unusedSafe.Travel["AbsAxis"] = new AxisTravel { Min = 0, Max = 10 };
            var config = unusedSafe.CycleConfig();
            config.Tasks[0].Axes[0].SafePos = 99;
            await unusedSafe.WriteConfigAsync(config);
            var started = await unusedSafe.Engine.StartAsync();
            Assert.True(started.Success, started.Message);
            await WaitUntil(() => unusedSafe.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
            Assert.Equal(AgingEngineState.Stopped, unusedSafe.Engine.State);
        }

        await using (var safeOut = await EngineWorld.ReadyAsync())
        {
            safeOut.Travel["PulseAxis"] = new AxisTravel { Min = 2, Max = 10 };
            var config = safeOut.CycleConfig();
            config.EndStep = [];
            config.Tasks[0].SafeAxes.Add(new BurnInAxis
            {
                AxisGroup = "Carrier",
                AxisIndex = 2,
                AxisName = "PulseAxis",
                StartPos = 0,
                EndPos = 0,
                SafePos = 12,
                SpeedName = "Move",
                Enabled = true,
            });
            await safeOut.WriteConfigAsync(config);
            var failed = await safeOut.Engine.StartAsync();
            Assert.False(failed.Success);
            Assert.Contains("安全位", failed.Message, StringComparison.Ordinal);
            Assert.Contains("PulseAxis", failed.Message, StringComparison.Ordinal);
        }

        await using (var finishOut = await EngineWorld.ReadyAsync())
        {
            finishOut.Travel["AbsAxis"] = new AxisTravel { Min = 0, Max = 4 };
            var config = finishOut.CycleConfig();
            config.Tasks[0].Axes[0].StartPos = 1;
            config.Tasks[0].Axes[0].EndPos = 3;
            config.EndStep =
            [
                new BurnInAxis
                {
                    AxisGroup = "Carrier",
                    AxisIndex = 0,
                    AxisName = "AbsAxis",
                    StartPos = 8,
                    EndPos = 3,
                    SafePos = 1,
                    SpeedName = "Move",
                    Enabled = true,
                },
            ];
            await finishOut.WriteConfigAsync(config);
            var failed = await finishOut.Engine.StartAsync();
            Assert.False(failed.Success);
            Assert.Contains("收尾回起点位置", failed.Message, StringComparison.Ordinal);
        }
    }

    [Fact(Timeout = 8000)]
    public async Task Soft_travel_allows_the_reference_rounding_margin()
    {
        await using var world = await EngineWorld.ReadyAsync();
        world.Travel["AbsAxis"] = new AxisTravel { Min = 0, Max = 5 };
        var within = world.CycleConfig();
        within.Tasks[0].Axes[0].EndPos = 5.0005;
        await world.WriteConfigAsync(within);
        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);

        var outside = world.CycleConfig();
        outside.Tasks[0].Axes[0].EndPos = 5.002;
        await world.WriteConfigAsync(outside);
        var failed = await world.Engine.StartAsync();
        Assert.False(failed.Success);
        Assert.Contains("软行程", failed.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task DryRun_skips_di_sampling()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(dryRun: true);
        config.Tasks[0].DiSignals.Add(new BurnInDiSignal
        {
            DiName = "ClampExtended",
            Enabled = true,
            SampleSeconds = 0.05,
            ExpectedLevel = 1,
        });
        await world.WriteConfigAsync(config);
        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Equal(0, world.Engine.Current.Stats.DiEvents);
    }

    [Fact(Timeout = 8000)]
    public async Task Precheck_rejects_the_same_physical_axis_referenced_through_two_groups()
    {
        var fixture = ConfigHardwareFixture.ReadProjection();
        var projection = fixture with
        {
            AxisGroups =
            [
                .. fixture.AxisGroups,
                new AxisGroupInfo { Name = "Alias", Axes = ["AbsAxis"] },
            ],
        };
        await using var world = await EngineWorld.ReadyAsync(projection: projection);
        var config = world.CycleConfig();
        config.Tasks[0].Axes.Add(new BurnInAxis
        {
            AxisGroup = "Alias",
            AxisIndex = 0,
            AxisName = "AbsAxis",
            StartPos = 0,
            EndPos = 5,
            SafePos = 0,
            SpeedName = "Move",
            Enabled = true,
        });
        await world.WriteConfigAsync(config);
        var result = await world.Engine.StartAsync();
        Assert.False(result.Success);
        Assert.Contains("重复引用轴", result.Message, StringComparison.Ordinal);
        Assert.Contains("AbsAxis", result.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task Finish_move_failure_after_a_completed_run_marks_the_run_faulted()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.Tasks[0].Axes[0].StartPos = 0;
        config.Tasks[0].Axes[0].EndPos = 8;
        await world.WriteConfigAsync(config);
        world.Motion.FailMovesStartingAt = 3;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Contains("失败", world.Engine.Current.Message, StringComparison.Ordinal);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
    }

    [Fact(Timeout = 8000)]
    public async Task Wrap_up_failure_after_user_stop_raises_axis_alarm()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.Tasks[0].Axes[0].StartPos = 0;
        config.Tasks[0].Axes[0].EndPos = 8;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);
        world.Motion.FailMovesStartingAt = 2;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call.StartsWith("Move:", StringComparison.Ordinal)));
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.False(world.Alarms.IsActive(AlarmCode.PrecheckFailed));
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
        Assert.Equal(0, world.Engine.Current.CompletedCycles);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.False(world.Alarms.IsActive(AlarmCode.PrecheckFailed));
    }

    [Fact(Timeout = 20000)]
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
        world.Motion.Inner.HoldWaitedMoves = true;
        var idleSince = Environment.TickCount64;
        await WaitUntil(() =>
        {
            if (world.Motion.Inner.ReadAxisStatuses().Any(axis => axis.Moving))
            {
                return true;
            }

            return Environment.TickCount64 - idleSince >= 200;
        });
        var pausedCycles = world.Engine.Current.CompletedCycles;
        var pausedElapsed = world.Engine.Current.Elapsed;
        var pauseDeadline = Environment.TickCount64 + 150;
        while (Environment.TickCount64 < pauseDeadline)
        {
            Assert.Equal(AgingEngineState.Paused, world.Engine.State);
            Assert.Equal(pausedCycles, world.Engine.Current.CompletedCycles);
            Assert.Equal(pausedElapsed, world.Engine.Current.Elapsed);
            await Task.Delay(15);
        }

        world.Motion.Inner.HoldWaitedMoves = false;
        world.Motion.Inner.ReleaseWaitedMoves();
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
    public async Task Unconfirmed_stop_during_wrap_up_escalates_and_faults()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.Tasks[0].Axes[0].StartPos = 0;
        config.Tasks[0].Axes[0].EndPos = 10;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(40);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);
        world.Motion.Inner.UnconfirmedMoveAxes.Add("AbsAxis");
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Contains(world.Motion.Calls, call => call == "EStop");
        Assert.Contains("无法确认停稳", world.Engine.Current.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task Step_fault_cancels_siblings_and_unconfirmed_stop_wins()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 1;
        config.MaxConsecutiveFailures = 1;
        config.Tasks = [world.AxisTask("并行", ("AbsAxis", 0, 0, 8), ("EcAxis", 1, 0, 6))];
        await world.WriteConfigAsync(config);
        world.Motion.Inner.HoldWaitedMoves = true;
        world.Motion.Inner.UnconfirmedMoveAxes.Add("AbsAxis");
        world.Motion.Inner.UnconfirmedStopAxes.Add("EcAxis");

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Contains(world.Motion.Calls, call => call == "EStop");
        Assert.Contains("无法确认停稳", world.Engine.Current.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task Cancelling_home_waits_for_the_axis_and_escalates_unconfirmed_stop()
    {
        await using var world = await EngineWorld.ReadyAsync(home: false);
        world.Motion.Inner.HomeHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.Inner.UnconfirmedStopAxes.Add("AbsAxis");
        using var cts = new CancellationTokenSource();
        var home = world.Engine.HomeAgingAxesAsync(cts.Token);
        await WaitUntil(() => world.Motion.Inner.GetAxisStatus("AbsAxis")?.Moving == true);
        cts.Cancel();
        var result = await home.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(result.Success);
        Assert.Contains("无法确认停稳", result.Message, StringComparison.Ordinal);
        Assert.Contains(world.Motion.Calls, call => call == "EStop");
        Assert.False(world.Motion.Inner.GetAxisStatus("AbsAxis")!.Moving);
    }

    [Fact(Timeout = 8000)]
    public async Task Start_is_refused_before_precheck_motion_when_enabled_door_is_open()
    {
        var projection = ConfigHardwareFixture.ReadProjection() with { IsDoorEnable = true };
        await using var world = await EngineWorld.ReadyAsync(projection: projection);
        world.Motion.Inner.DoorOpen = true;
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();

        Assert.False(started.Success);
        Assert.Contains("安全门", started.Message, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Enable:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Cylinder:", StringComparison.Ordinal));
    }

    [Fact(Timeout = 8000)]
    public async Task Start_is_refused_before_precheck_motion_when_enabled_grating_is_blocked()
    {
        var projection = ConfigHardwareFixture.ReadProjection() with { IsGratingEnable = true };
        await using var world = await EngineWorld.ReadyAsync(projection: projection);
        world.Motion.Inner.GratingBlocked = true;
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();

        Assert.False(started.Success);
        Assert.Contains("光栅", started.Message, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Cylinder:", StringComparison.Ordinal));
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

    [Fact(Timeout = 8000)]
    public async Task Door_abort_decelerates_instead_of_emergency_stop()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.MoveSpans.Count > 0);
        world.Motion.ClearCalls();

        var aborted = await world.Engine.AbortAsync("安全门打开");
        Assert.True(aborted.Success, aborted.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Faulted);

        Assert.Contains(world.Motion.Calls, call => call == "StopAll");
        Assert.DoesNotContain(world.Motion.Calls, call => call == "EStop");
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Move:", StringComparison.Ordinal) && call.EndsWith(":0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Missing_machine_setting_refuses_start_when_shield_output_is_on()
    {
        var projection = ConfigHardwareFixture.ReadProjection() with
        {
            HasMachineSetting = false,
            IsDoorEnable = false,
            IsGratingEnable = false,
        };
        await using var world = await EngineWorld.ReadyAsync(projection: projection);
        Assert.True((await world.Motion.WriteDoAsync(ShieldOutputs.SafetyDoorShielding, true)).Success);

        var started = await world.Engine.StartAsync();

        Assert.False(started.Success);
        Assert.Contains("屏蔽", started.Message, StringComparison.Ordinal);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
    }

    [Fact(Timeout = 8000)]
    public async Task Cylinders_extend_dwell_retract_and_dwell_in_list_order()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withCylinder: true);
        config.Tasks[0].Cylinders[0].DelayMs = 60;
        await world.WriteConfigAsync(config);
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call == "Cylinder:Clamp:Extend"));
        Assert.Equal(1, world.Motion.Calls.Count(call => call == "Cylinder:Clamp:Retract"));
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        var cylinderCalls = world.Motion.Calls.Where(call => call.StartsWith("Cylinder:Clamp:", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Cylinder:Clamp:Retract", "Cylinder:Clamp:Extend", "Cylinder:Clamp:Retract"], cylinderCalls);
        Assert.True(world.Motion.CylinderRetractAt >= world.Motion.CylinderExtendAt + TimeSpan.FromMilliseconds(40));
        Assert.Equal(1, world.Engine.Current.Stats.CylinderActions);
    }

    [Fact(Timeout = 8000)]
    public async Task Do_toggle_counts_on_and_off_and_dwells_after_turning_off()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withDo: true);
        config.Tasks[0].DoSignals[0].DelayMs = 50;
        config.EndStep = [];
        await world.WriteConfigAsync(config);
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call == "Do:TriColorGreenLight:True"));
        Assert.DoesNotContain(world.Motion.Calls, call => call == "Do:TriColorGreenLight:False");
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Equal(2, world.Engine.Current.Stats.DoToggles);
        Assert.True(world.Motion.DoOffAt >= world.Motion.DoOnAt + TimeSpan.FromMilliseconds(30));
        Assert.True(DateTime.UtcNow - DateTime.UnixEpoch >= world.Motion.DoOffAt + TimeSpan.FromMilliseconds(30));
    }

    [Fact(Timeout = 8000)]
    public async Task DryRun_counts_axis_cylinder_and_do_statistics_without_outputs()
    {
        await using var world = await EngineWorld.ReadyAsync();
        await world.WriteConfigAsync(world.CycleConfig(dryRun: true, withDo: true, withCylinder: true));
        world.Motion.ClearCalls();

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Equal(1, world.Engine.Current.Stats.AxisCycles);
        Assert.Equal(1, world.Engine.Current.Stats.CylinderActions);
        Assert.Equal(2, world.Engine.Current.Stats.DoToggles);
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Cylinder:", StringComparison.Ordinal));
        Assert.DoesNotContain(world.Motion.Calls, call => call.StartsWith("Do:", StringComparison.Ordinal));
    }

    [Fact(Timeout = 8000)]
    public async Task Stop_cancels_cylinder_dwell_without_waiting_out_the_delay()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withCylinder: true);
        config.RepeatTimes = 5;
        config.Tasks[0].Cylinders[0].DelayMs = 4000;
        await world.WriteConfigAsync(config);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call == "Cylinder:Clamp:Extend"));
        var stopping = world.Engine.StopAsync();
        await stopping.WaitAsync(TimeSpan.FromSeconds(3));
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
    }

    [Fact(Timeout = 8000)]
    public async Task Cylinder_failure_raises_cylinder_fault_and_does_not_count_the_cycle()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withCylinder: true);
        config.MaxConsecutiveFailures = 1;
        config.Tasks[0].Cylinders[0].DelayMs = 1;
        await world.WriteConfigAsync(config);
        world.Motion.Inner.FailCylinderExtend = true;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal(0, world.Engine.Current.CompletedCycles);
        Assert.Equal([AlarmCode.CylinderFault], world.Alarms.Active.Select(alarm => alarm.Code));
    }

    [Fact(Timeout = 8000)]
    public async Task Do_failure_raises_only_io_fault()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withDo: true);
        config.MaxConsecutiveFailures = 1;
        await world.WriteConfigAsync(config);
        world.Motion.Inner.FailDoWrites.Add("TriColorGreenLight");

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal([AlarmCode.IoFault], world.Alarms.Active.Select(alarm => alarm.Code));
    }

    [Fact(Timeout = 8000)]
    public async Task Di_failure_raises_only_io_fault()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.MaxConsecutiveFailures = 1;
        config.Tasks[0].DiSignals.Add(new BurnInDiSignal
        {
            DiName = "ClampExtended",
            Enabled = true,
            SampleSeconds = 0.05,
            ExpectedLevel = 1,
        });
        await world.WriteConfigAsync(config);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal([AlarmCode.IoFault], world.Alarms.Active.Select(alarm => alarm.Code));
    }

    [Fact(Timeout = 8000)]
    public async Task Wrap_up_failure_after_user_stop_raises_only_axis_alarm()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);
        world.Motion.FailMovesStartingAt = 2;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call.StartsWith("Move:", StringComparison.Ordinal)));
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal([AlarmCode.AxisAlarm], world.Alarms.Active.Select(alarm => alarm.Code));
    }

    [Fact(Timeout = 8000)]
    public async Task Cycle_failure_followed_by_wrap_up_failure_raises_both_source_alarms()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withCylinder: true);
        config.MaxConsecutiveFailures = 1;
        config.Tasks[0].Cylinders[0].DelayMs = 1;
        await world.WriteConfigAsync(config);
        world.Motion.Inner.FailCylinderExtend = true;
        world.Motion.FailMovesStartingAt = 3;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Equal(
            [AlarmCode.AxisAlarm, AlarmCode.CylinderFault],
            world.Alarms.Active.Select(alarm => alarm.Code).OrderBy(code => code));
    }

    [Fact(Timeout = 8000)]
    public async Task Normal_user_stop_raises_no_alarms()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Empty(world.Alarms.Active);
    }

    [Fact(Timeout = 8000)]
    public async Task Failed_cycle_occupies_a_repeat_slot_but_is_not_counted_as_completed()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 2;
        config.MaxConsecutiveFailures = 0;
        await world.WriteConfigAsync(config);
        world.Motion.FailNextMoves = 1;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.Equal(1, world.Engine.Current.CompletedCycles);
        Assert.Equal(1, world.Engine.Current.Stats.CycleCount);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.False(world.Alarms.IsActive(AlarmCode.PrecheckFailed));
    }

    [Fact(Timeout = 8000)]
    public async Task User_stop_during_cylinder_sensor_wait_does_not_raise_cylinder_fault()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withCylinder: true);
        config.RepeatTimes = 20;
        config.Tasks[0].Cylinders[0].DelayMs = 1;
        await world.WriteConfigAsync(config);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);
        world.Motion.ClearCalls();
        world.Motion.Inner.HoldCylinderMoves = true;
        await WaitUntil(() => world.Motion.Calls.Any(call =>
            call is "Cylinder:Clamp:Extend" or "Cylinder:Clamp:Retract"));
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.False(world.Alarms.IsActive(AlarmCode.CylinderFault));
        Assert.False(world.Alarms.IsActive(AlarmCode.AxisAlarm));
    }

    [Fact(Timeout = 8000)]
    public async Task User_stop_during_safe_axis_move_does_not_raise_axis_alarm()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.Tasks[0].SafeAxes.Add(new BurnInAxis
        {
            AxisGroup = "Carrier",
            AxisIndex = 2,
            AxisName = "PulseAxis",
            StartPos = 0,
            EndPos = 0,
            SafePos = 3,
            SpeedName = "Move",
            Enabled = true,
        });
        await world.WriteConfigAsync(config);
        world.Motion.Inner.HoldWaitedMoves = true;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call.StartsWith("Move:PulseAxis:", StringComparison.Ordinal)));
        var stopping = world.Engine.StopAsync();
        world.Motion.Inner.ReleaseWaitedMoves();
        await stopping;
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.False(world.Alarms.IsActive(AlarmCode.AxisAlarm));
    }

    [Fact(Timeout = 8000)]
    public async Task User_stop_during_do_write_does_not_raise_io_fault()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withDo: true);
        config.RepeatTimes = 20;
        await world.WriteConfigAsync(config);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);
        world.Motion.ClearCalls();
        world.Motion.Inner.HoldDoWrites = true;
        await WaitUntil(() => world.Motion.Calls.Any(call => call.StartsWith("Do:TriColorGreenLight:", StringComparison.Ordinal)));
        await world.Engine.StopAsync();
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
        Assert.False(world.Alarms.IsActive(AlarmCode.IoFault));
    }

    [Fact(Timeout = 8000)]
    public async Task Sibling_cancellation_after_axis_failure_does_not_raise_cylinder_fault()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(withCylinder: true);
        config.RepeatTimes = 20;
        config.MaxConsecutiveFailures = 1;
        config.Tasks[0].Cylinders[0].DelayMs = 1;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(300);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Running);
        world.Motion.ClearCalls();
        world.Motion.Inner.HoldCylinderMoves = true;
        await WaitUntil(() => world.Motion.Calls.Any(call =>
            call is "Cylinder:Clamp:Extend" or "Cylinder:Clamp:Retract"));
        world.Motion.FailNextMoves = 1;
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.False(world.Alarms.IsActive(AlarmCode.CylinderFault));
    }

    [Fact(Timeout = 8000)]
    public async Task Abort_during_wrap_up_move_does_not_raise_axis_alarm()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 1;
        await world.WriteConfigAsync(config);
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(200);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.MoveSpans.Count >= 2);
        await WaitUntil(() => world.Engine.State == AgingEngineState.Stopping);
        await world.Engine.AbortAsync("安全中止");
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.False(world.Alarms.IsActive(AlarmCode.AxisAlarm));
    }

    [Fact(Timeout = 8000)]
    public async Task Engine_move_timeout_still_raises_axis_alarm()
    {
        await using var world = await EngineWorld.ReadyAsync(moveTimeout: TimeSpan.FromMilliseconds(200));
        var config = world.CycleConfig();
        config.MaxConsecutiveFailures = 1;
        await world.WriteConfigAsync(config);
        world.Motion.Inner.HoldWaitedMoves = true;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        Assert.Contains("超时", world.Engine.Current.Message, StringComparison.Ordinal);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        var session = Assert.Single(world.FinishedSessions);
        Assert.Contains(session.Faults, fault => fault.Code == nameof(AlarmCode.AxisAlarm));
    }

    [Fact(Timeout = 8000)]
    public async Task Unconfirmed_stop_after_retried_cycle_failure_still_raises_critical()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 20;
        config.MaxConsecutiveFailures = 0;
        await world.WriteConfigAsync(config);
        world.Motion.FailNextMoves = 1;
        world.Motion.MoveDelay = TimeSpan.FromMilliseconds(80);

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Engine.Current.CompletedCycles >= 1);
        world.Motion.Inner.HoldWaitedMoves = true;
        world.Motion.Inner.UnconfirmedStopAxes.Add("AbsAxis");
        await WaitUntil(() => world.Motion.Inner.ReadAxisStatuses().Any(axis => axis.Name == "AbsAxis" && axis.Moving));
        var stopping = world.Engine.StopAsync();
        world.Motion.Inner.ReleaseWaitedMoves();
        await stopping;
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);

        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);
        var alarm = Assert.Single(world.Alarms.Active, item => item.Code == AlarmCode.AxisAlarm);
        Assert.Equal(AlarmSeverity.Critical, alarm.Severity);
    }

    [Fact(Timeout = 8000)]
    public async Task Failed_cycle_retry_delay_is_cancellable()
    {
        await using var world = await EngineWorld.ReadyAsync(retryDelay: TimeSpan.FromSeconds(5));
        var config = world.CycleConfig();
        config.RepeatTimes = 5;
        config.MaxConsecutiveFailures = 0;
        await world.WriteConfigAsync(config);
        world.Motion.FailNextMoves = 1;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.SnapshotLogs().Any(entry => entry.Level == "Error"));
        var stopping = world.Engine.StopAsync();
        await stopping.WaitAsync(TimeSpan.FromSeconds(2));
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(AgingEngineState.Stopped, world.Engine.State);
    }

    [Fact(Timeout = 8000)]
    public async Task Cycle_progress_counts_only_finished_attempts()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig();
        config.RepeatTimes = 2;
        await world.WriteConfigAsync(config);
        world.Motion.Inner.HoldWaitedMoves = true;

        var started = await world.Engine.StartAsync();
        Assert.True(started.Success, started.Message);
        await WaitUntil(() => world.Motion.Calls.Any(call => call.StartsWith("Move:AbsAxis:", StringComparison.Ordinal)));
        Assert.Equal(0, world.Engine.Current.Progress);
        var stopping = world.Engine.StopAsync();
        world.Motion.Inner.ReleaseWaitedMoves();
        await stopping;
        await WaitUntil(() => world.Engine.State is AgingEngineState.Stopped or AgingEngineState.Faulted);
        Assert.Equal(0, world.Engine.Current.CompletedCycles);
        Assert.True(world.Engine.Current.Progress < 1);
    }

    [Fact(Timeout = 8000)]
    public async Task DryRun_without_enabled_steps_is_rejected_before_the_loop()
    {
        await using var world = await EngineWorld.ReadyAsync();
        var config = world.CycleConfig(dryRun: true);
        config.Tasks[0].Enabled = false;
        await world.WriteConfigAsync(config);

        var started = await world.Engine.StartAsync();
        Assert.False(started.Success);
        Assert.Contains("步骤", started.Message, StringComparison.Ordinal);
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
        private EngineWorld(string root, MotionConfigProjection? projection, TimeSpan? retryDelay, TimeSpan? moveTimeout)
        {
            Root = root;
            Events = new EventAggregator();
            InnerMotion = new FakeMotionAdapter(projection ?? ConfigHardwareFixture.ReadProjection());
            Motion = new ScriptedMotion(InnerMotion);
            AgingEngine? engine = null;
            Store = new BurnInConfigStore(() => engine?.State ?? AgingEngineState.Idle, root);
            Alarms = new AlarmService(Events);
            Auth = Substitute.For<IAuthService>();
            Auth.Current.Returns(new AccountInfo { UserName = "admin", Role = UserRole.Admin });
            Engine = engine = new AgingEngine(
                Store,
                new BurnInConfigValidator(),
                Motion,
                new MemoryTravel(this),
                Alarms,
                Auth,
                Events,
                failedCycleRetryDelay: retryDelay ?? TimeSpan.Zero,
                moveTimeout: moveTimeout);
            Events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Subscribe(
                payload => RunUpdates.Add(payload.Run.Copy()),
                ThreadOption.PublisherThread,
                keepSubscriberReferenceAlive: true);
            Events.GetEvent<PubSubEvent<AgingSessionFinishedEvent>>().Subscribe(
                payload => FinishedSessions.Add(payload.Session),
                ThreadOption.PublisherThread,
                keepSubscriberReferenceAlive: true);
            Engine.RunLog += entry =>
            {
                lock (_logGate)
                {
                    Logs.Add(entry);
                }
            };
        }

        private readonly object _logGate = new();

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

        public List<AgingSessionRecord> FinishedSessions { get; } = [];

        public List<RunEvent> Logs { get; } = [];

        public RunEvent[] SnapshotLogs()
        {
            lock (_logGate)
            {
                return Logs.ToArray();
            }
        }

        public static EngineWorld Create(
            MotionConfigProjection? projection = null,
            TimeSpan? retryDelay = null,
            TimeSpan? moveTimeout = null) =>
            new(Directory.CreateTempSubdirectory("agingtool-engine-").FullName, projection, retryDelay, moveTimeout);

        public static MotionConfigProjection WithEncoder(string axisName)
        {
            var projection = ConfigHardwareFixture.ReadProjection();
            return projection with
            {
                Axes = projection.Axes
                    .Select(axis => axis.Name == axisName ? axis with { IsHasEncoder = true } : axis)
                    .ToArray(),
            };
        }

        public static async Task<EngineWorld> ReadyAsync(
            bool home = true,
            MotionConfigProjection? projection = null,
            TimeSpan? retryDelay = null,
            TimeSpan? moveTimeout = null)
        {
            var world = Create(projection, retryDelay, moveTimeout);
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

        public TaskCompletionSource? MoveHold { get; set; }

        public TimeSpan ConnectDelay { get; set; }

        public int FailNextMoves { get; set; }

        public TimeSpan CylinderExtendAt { get; private set; }

        public TimeSpan CylinderRetractAt { get; private set; }

        public TimeSpan DoOnAt { get; private set; }

        public TimeSpan DoOffAt { get; private set; }

        public int? FailMovesStartingAt { get; set; }

        private int _moveCount;

        public double EncoderOffset { get; set; }

        public List<string> Calls { get; } = [];

        public List<MoveSpan> MoveSpans { get; } = [];

        public int MaxConcurrentMoves => _maxConcurrentMoves;

        public MotionConnectionState ConnectionState => Inner.ConnectionState;

        public bool IsConnected => Inner.IsConnected;

        public string? LastError => Inner.LastError;

        public string? SafetyConfigWarning => Inner.SafetyConfigWarning;

        public MotionConfigProjection Config => Inner.Config;

        public MotionConfigProjection LoadedConfig => Inner.LoadedConfig;

        public bool AutoOpen => Inner.AutoOpen;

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
                CylinderExtendAt = TimeSpan.Zero;
                CylinderRetractAt = TimeSpan.Zero;
                DoOnAt = TimeSpan.Zero;
                DoOffAt = TimeSpan.Zero;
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
            if (MoveHold is not null)
            {
                try
                {
                    await MoveHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return OperationResult.Fail("已取消。");
                }
            }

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
                _moveCount++;
                if (FailNextMoves > 0 || (FailMovesStartingAt is int startAt && _moveCount >= startAt))
                {
                    if (FailNextMoves > 0)
                    {
                        FailNextMoves--;
                    }

                    return OperationResult.Fail($"轴 {axisName} 运动失败。");
                }

                if (MoveDelay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(MoveDelay, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return OperationResult.Fail("已取消。");
                    }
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
            Record("Cylinder:" + cylinderName + ":Extend");
            CylinderExtendAt = DateTime.UtcNow - DateTime.UnixEpoch;
            return Inner.CylinderExtendAsync(cylinderName, waitForSensor, cancellationToken);
        }

        public Task<OperationResult> CylinderRetractAsync(string cylinderName, bool waitForSensor, CancellationToken cancellationToken = default)
        {
            Record("Cylinder:" + cylinderName);
            Record("Cylinder:" + cylinderName + ":Retract");
            CylinderRetractAt = DateTime.UtcNow - DateTime.UnixEpoch;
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

        public async Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default)
        {
            Record("Do:" + name + ":" + value);
            var now = DateTime.UtcNow - DateTime.UnixEpoch;
            if (value)
            {
                DoOnAt = now;
            }
            else if (DoOffAt == TimeSpan.Zero)
            {
                DoOffAt = now;
            }

            return await Inner.WriteDoAsync(name, value, cancellationToken).ConfigureAwait(false);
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
