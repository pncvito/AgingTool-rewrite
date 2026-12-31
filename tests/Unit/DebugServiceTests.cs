using AgingTool.Modules.Alarm;
using AgingTool.Modules.Debug;
using AgingTool.Modules.Motion;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class DebugServiceTests
{
    [Fact]
    public async Task Find_travel_succeeds_when_homed_and_writes_axis_travel_json()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(-38, found.Min);
        Assert.Equal(58, found.Max);
        Assert.Equal(-38, found.Start);
        Assert.Equal(58, found.End);
        Assert.Equal(JogDirection.Negative, world.Motion.JogCalls[0].Direction);
        Assert.Equal(50, world.Motion.JogCalls[0].Velocity);
        var loaded = world.Travel.Load();
        Assert.True(loaded.ContainsKey("AbsAxis"));
        Assert.Equal(-38, loaded["AbsAxis"].Min);
        Assert.Equal(58, loaded["AbsAxis"].Max);
        Assert.Equal("自动寻限位", loaded["AbsAxis"].Source);
        Assert.True(File.Exists(world.TravelPath));
        var json = await File.ReadAllTextAsync(world.TravelPath);
        Assert.Contains("AbsAxis", json, StringComparison.Ordinal);
        Assert.Contains("\"Min\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Max\"", json, StringComparison.Ordinal);
        Assert.Contains("自动寻限位", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_travel_stays_successful_when_soft_travel_save_fails_and_logs_the_note()
    {
        var log = new RecordingOperationLog();
        await using var world = await DebugWorld.CreateAsync(operationLog: log);
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Directory.CreateDirectory(world.TravelPath);

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(-38, found.Start);
        Assert.Equal(58, found.End);
        Assert.Contains("软行程保存失败", found.Message, StringComparison.Ordinal);
        var entry = Assert.Single(log.Entries, item => item.Action == "寻找限位");
        Assert.Equal("手动调试", entry.Category);
        Assert.True(entry.Success);
        Assert.Contains("软行程保存失败", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("安全距离 2", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("起点 -38", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("终点 58", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_find_travel_fills_the_row_when_soft_travel_save_fails()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Directory.CreateDirectory(world.TravelPath);

        FindTravelAxisResult? reported = null;
        var result = await world.Debug.RunFindTravelBatchAsync(
            new FindTravelBatchRequest
            {
                Steps =
                [
                    new FindTravelBatchStep
                    {
                        Targets = [new FindTravelTarget { AxisName = "AbsAxis", SpeedName = "Move" }],
                    },
                ],
            },
            axis => reported = axis);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(reported);
        Assert.Equal(-38, reported!.Start);
        Assert.Equal(58, reported.End);
        Assert.Equal(-38, world.Motion.GetAxisStatus("AbsAxis")!.CommandPosition);
    }

    [Fact]
    public async Task Batch_find_travel_logs_each_successful_seek_including_the_save_failure_note()
    {
        var log = new RecordingOperationLog();
        await using var world = await DebugWorld.CreateAsync(operationLog: log);
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Directory.CreateDirectory(world.TravelPath);

        var result = await world.Debug.RunFindTravelBatchAsync(
            new FindTravelBatchRequest
            {
                SafetyDistance = 2,
                MaxTravel = 1000,
                Steps =
                [
                    new FindTravelBatchStep
                    {
                        Targets = [new FindTravelTarget { AxisName = "AbsAxis", SpeedName = "Move" }],
                    },
                ],
            });

        Assert.True(result.Success, result.Message);
        var entry = Assert.Single(log.Entries, item => item.Action == "寻找限位" && item.Success);
        Assert.Equal("手动调试", entry.Category);
        Assert.Contains("AbsAxis", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("安全距离 2", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("最大寻找行程 1000", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("负限位 -40", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("正限位 60", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("起点 -38", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("终点 58", entry.Detail, StringComparison.Ordinal);
        Assert.Contains("软行程保存失败", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Find_travel_seeks_positive_limit_first_when_home_direction_is_positive()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("PulseAxis", -20, 80);
        world.Motion.UpdateAxisInfo("PulseAxis", axis => axis with { HomeDirection = 1, IsAbsEncoder = false });
        Assert.True((await world.Motion.HomeAxisAsync("PulseAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("PulseAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(JogDirection.Positive, world.Motion.JogCalls[0].Direction);
        Assert.Equal(JogDirection.Negative, world.Motion.JogCalls[1].Direction);
        Assert.Equal(-18, found.Start);
        Assert.Equal(78, found.End);
    }

    [Fact]
    public async Task Find_travel_seeks_negative_limit_first_when_home_direction_is_not_positive()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("PulseAxis", -20, 80);
        world.Motion.UpdateAxisInfo("PulseAxis", axis => axis with { HomeDirection = 0, IsAbsEncoder = false });
        Assert.True((await world.Motion.HomeAxisAsync("PulseAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("PulseAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(JogDirection.Negative, world.Motion.JogCalls[0].Direction);
        Assert.Equal(JogDirection.Positive, world.Motion.JogCalls[1].Direction);
        Assert.Equal(-18, found.Min);
        Assert.Equal(78, found.Max);
    }

    [Fact]
    public async Task Absolute_encoder_axis_seeks_the_negative_limit_first()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        world.Motion.UpdateAxisInfo("AbsAxis", axis => axis with
        {
            HomeDirection = 1,
            IsAbsEncoder = true,
            HomeKind = AxisHomeKind.AbsoluteEncoder,
        });
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(JogDirection.Negative, world.Motion.JogCalls[0].Direction);
        Assert.Equal(JogDirection.Positive, world.Motion.JogCalls[1].Direction);
    }

    [Fact]
    public async Task Find_travel_uses_the_side_nearer_home_position_as_start()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("PulseAxis", -20, 80);
        world.Motion.UpdateAxisInfo("PulseAxis", axis => axis with
        {
            HomeDirection = 1,
            HomePosition = 70,
            IsAbsEncoder = false,
        });
        Assert.True((await world.Motion.HomeAxisAsync("PulseAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("PulseAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(-18, found.Min);
        Assert.Equal(78, found.Max);
        Assert.Equal(78, found.Start);
        Assert.Equal(-18, found.End);
        var loaded = world.Travel.Load();
        Assert.Equal(-18, loaded["PulseAxis"].Min);
        Assert.Equal(78, loaded["PulseAxis"].Max);
    }

    [Fact]
    public async Task Find_travel_rounds_recipe_start_and_end_to_three_decimals_and_keeps_unrounded_axis_travel()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40.1234, 60.5678);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis", safetyDistance: 2, maxTravel: 1000);

        Assert.True(found.Success, found.Message);
        Assert.Equal(-38.1234, found.Min);
        Assert.Equal(58.5678, found.Max);
        Assert.Equal(-38.123, found.Start);
        Assert.Equal(58.568, found.End);
        var loaded = world.Travel.Load();
        Assert.Equal(-38.1234, loaded["AbsAxis"].Min);
        Assert.Equal(58.5678, loaded["AbsAxis"].Max);
    }

    [Fact]
    public async Task Find_travel_is_rejected_when_the_axis_is_not_homed()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis");

        Assert.False(found.Success);
        Assert.Contains("回零", found.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(world.TravelPath));
        Assert.False(world.Motion.TryGetLastSearch("AbsAxis", out _, out _));
    }

    [Fact]
    public async Task Cancel_during_limit_search_stops_the_axis()
    {
        await using var world = await DebugWorld.CreateAsync(
            delay: (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token));
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        using var cts = new CancellationTokenSource();
        var finding = world.Debug.FindAxisTravelAsync("AbsAxis", cancellationToken: cts.Token);
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("AbsAxis")?.Moving == true);

        cts.Cancel();
        var found = await finding;

        Assert.False(found.Success);
        Assert.False(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
    }

    [Fact]
    public async Task Exception_during_limit_search_stops_the_axis()
    {
        await using var world = await DebugWorld.CreateAsync(
            delay: (_, _) => throw new InvalidOperationException("寻限位轮询失败。"));
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis");

        Assert.False(found.Success);
        Assert.Contains("寻限位轮询失败", found.Message, StringComparison.Ordinal);
        Assert.False(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
    }

    [Fact]
    public async Task Jog_is_rejected_while_limit_search_is_running()
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var world = await DebugWorld.CreateAsync(delay: (_, token) => hold.Task.WaitAsync(token));
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var finding = world.Debug.FindAxisTravelAsync("AbsAxis");
        await WaitUntilAsync(() => world.Debug.GetGate().Message?.Contains("寻限位", StringComparison.Ordinal) == true);

        var jog = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 10);
        Assert.False(jog.Success);
        Assert.Contains("寻限位", jog.Message, StringComparison.Ordinal);
        Assert.False(world.Debug.GetGate().MotionAllowed);

        var stopped = await world.Debug.StopAllMotorsAsync();
        Assert.True(stopped.Success, stopped.Message);
        hold.TrySetCanceled();
        var found = await finding;
        Assert.False(found.Success);
    }

    [Theory]
    [InlineData(AgingEngineState.Prechecking)]
    [InlineData(AgingEngineState.Running)]
    [InlineData(AgingEngineState.Paused)]
    [InlineData(AgingEngineState.Stopping)]
    public async Task Aging_active_blocks_motion_and_output_but_stop_still_works(AgingEngineState state)
    {
        await using var world = await DebugWorld.CreateAsync();
        Assert.True((await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        world.Engine.State = state;

        var jog = await world.Debug.JogStartAsync("EcAxis", JogDirection.Positive, 10);
        var output = await world.Debug.WriteOutputAsync("ClampExtend", true);
        var cylinder = await world.Debug.CylinderExtendAsync("Clamp");
        var home = await world.Debug.HomeAsync("AbsAxis");
        var find = await world.Debug.FindAxisTravelAsync("AbsAxis");
        var gate = world.Debug.GetGate();

        Assert.False(jog.Success);
        Assert.Contains("老化", jog.Message, StringComparison.Ordinal);
        Assert.False(output.Success);
        Assert.False(cylinder.Success);
        Assert.False(home.Success);
        Assert.False(find.Success);
        Assert.False(gate.MotionAllowed);
        Assert.False(gate.OutputAllowed);
        Assert.Contains("老化", gate.Message, StringComparison.Ordinal);

        var stopped = await world.Debug.StopAllMotorsAsync();
        Assert.True(stopped.Success, stopped.Message);
        Assert.False(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
    }

    [Fact]
    public async Task Disconnected_board_refuses_debug_operations_and_does_not_connect()
    {
        await using var world = await DebugWorld.CreateAsync(connect: false);

        var jog = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 10);
        var output = await world.Debug.WriteOutputAsync("ClampExtend", true);

        Assert.False(jog.Success);
        Assert.Contains("未连接", jog.Message, StringComparison.Ordinal);
        Assert.False(output.Success);
        Assert.False(world.Motion.IsConnected);
        Assert.Equal(MotionConnectionState.Disconnected, world.Motion.ConnectionState);
        Assert.False(world.Debug.GetGate().MotionAllowed);
    }

    [Fact]
    public async Task Emergency_stop_and_open_safety_circuit_block_motion()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.EmergencyStop = true;

        var estop = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 10);
        Assert.False(estop.Success);
        Assert.Contains("急停", estop.Message, StringComparison.Ordinal);

        world.Motion.EmergencyStop = false;
        world.Motion.SafetyCircuitOpen = true;
        var circuit = await world.Debug.EnableAsync("AbsAxis");
        Assert.False(circuit.Success);
        Assert.Contains("安全回路", circuit.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Latched_safety_alarm_blocks_motion_even_after_the_input_clears()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停已按下。");

        var jog = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 10);

        Assert.False(jog.Success);
        Assert.Contains("急停", jog.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Door_open_clamps_speed_and_refuses_home_and_limit_search()
    {
        await using var world = await DebugWorld.CreateAsync(doorEnabled: true);
        world.Motion.DoorOpen = true;
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var jog = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 50);
        Assert.True(jog.Success, jog.Message);
        Assert.Equal(10, world.Motion.LastJogVelocity);
        Assert.True(world.Debug.GetGate().SpeedLimited);

        Assert.True((await world.Debug.JogStopAsync("AbsAxis")).Success);
        var move = await world.Debug.MoveAbsoluteAsync("AbsAxis", 5, 80);
        Assert.True(move.Success, move.Message);
        Assert.Equal(10, world.Motion.LastMoveVelocity);

        var home = await world.Debug.HomeAsync("EcAxis");
        var find = await world.Debug.FindAxisTravelAsync("AbsAxis");
        Assert.False(home.Success);
        Assert.Contains("安全门", home.Message, StringComparison.Ordinal);
        Assert.False(find.Success);
    }

    [Fact]
    public async Task Shield_output_does_not_bypass_door_speed_limit()
    {
        await using var world = await DebugWorld.CreateAsync(doorEnabled: true);
        world.Motion.DoorOpen = true;
        world.Motion.DoorShield = true;
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var jog = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 50);
        Assert.True(jog.Success, jog.Message);
        Assert.Equal(10, world.Motion.LastJogVelocity);
        Assert.True(world.Debug.GetGate().SpeedLimited);
        Assert.True((await world.Debug.JogStopAsync("AbsAxis")).Success);
    }

    [Fact]
    public async Task Speed_above_configured_max_is_clamped()
    {
        await using var world = await DebugWorld.CreateAsync();

        var jog = await world.Debug.JogStartAsync("AbsAxis", JogDirection.Negative, 250);
        Assert.True(jog.Success, jog.Message);
        Assert.Equal(100, world.Motion.LastJogVelocity);

        var invalid = await world.Debug.JogStartAsync("EcAxis", JogDirection.Positive, 0);
        Assert.False(invalid.Success);
        Assert.Contains("速度", invalid.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Soft_travel_uses_the_rounding_margin_and_reports_missing_or_corrupt_files()
    {
        await using var world = await DebugWorld.CreateAsync();
        Assert.Equal(SoftTravelCheck.NotRecorded, world.Debug.CheckSoftTravel("AbsAxis", 0));

        var saved = await world.Travel.SaveAxisAsync("AbsAxis", new AxisTravel { Min = 0, Max = 10 });
        Assert.True(saved.Success, saved.Message);

        Assert.Equal(SoftTravelCheck.Inside, world.Debug.CheckSoftTravel("AbsAxis", 10));
        Assert.Equal(SoftTravelCheck.Inside, world.Debug.CheckSoftTravel("AbsAxis", 10.001));
        Assert.Equal(SoftTravelCheck.Outside, world.Debug.CheckSoftTravel("AbsAxis", 10.002));
        Assert.Equal(SoftTravelCheck.Outside, world.Debug.CheckSoftTravel("AbsAxis", -0.002));
        Assert.Equal(SoftTravelCheck.Inside, world.Debug.CheckSoftTravel("AbsAxis", -0.001));

        await File.WriteAllTextAsync(world.TravelPath, "{");
        Assert.Equal(SoftTravelCheck.Unreadable, world.Debug.CheckSoftTravel("AbsAxis", 1));

        var move = await world.Debug.MoveAbsoluteAsync("AbsAxis", 1, 10);
        Assert.False(move.Success);
        Assert.Contains("软行程", move.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Jog_stop_retries_then_escalates_to_emergency_stop_and_alarm()
    {
        await using var world = await DebugWorld.CreateAsync();
        Assert.True((await world.Debug.JogStartAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        world.Motion.UnconfirmedStopAxes.Add("AbsAxis");

        var stopped = await world.Debug.JogStopAsync("AbsAxis");

        Assert.False(stopped.Success);
        Assert.Contains("急停", stopped.Message, StringComparison.Ordinal);
        Assert.Equal(1 + MotionLimits.JogStopRetryCount, world.Motion.StopAxisCalls);
        Assert.Equal(1, world.Motion.EmergencyStopCalls);
        Assert.False(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.Equal(AlarmSeverity.Critical, world.Alarms.Active.Single(alarm => alarm.Code == AlarmCode.AxisAlarm).Severity);
    }

    [Fact]
    public async Task Shield_outputs_cannot_be_turned_on_while_detection_is_enabled()
    {
        await using var world = await DebugWorld.CreateAsync(doorEnabled: true, gratingEnabled: true);

        var doorOn = await world.Debug.WriteOutputAsync(ShieldOutputs.SafetyDoorShielding, true);
        var gratingOn = await world.Debug.WriteOutputAsync(ShieldOutputs.GratingShielding, true);
        Assert.False(doorOn.Success);
        Assert.Contains("屏蔽", doorOn.Message, StringComparison.Ordinal);
        Assert.False(gratingOn.Success);

        Assert.True((await world.Motion.WriteDoAsync(ShieldOutputs.SafetyDoorShielding, true)).Success);
        var doorOff = await world.Debug.WriteOutputAsync(ShieldOutputs.SafetyDoorShielding, false);
        Assert.True(doorOff.Success, doorOff.Message);
        Assert.Equal(false, world.Motion.ReadDo(ShieldOutputs.SafetyDoorShielding));
    }

    [Fact]
    public async Task Missing_machine_setting_cannot_turn_shield_outputs_on()
    {
        await using var world = await DebugWorld.CreateAsync(
            doorEnabled: false,
            gratingEnabled: false,
            hasMachineSetting: false);

        var doorOn = await world.Debug.WriteOutputAsync(ShieldOutputs.SafetyDoorShielding, true);
        var gratingOn = await world.Debug.WriteOutputAsync(ShieldOutputs.GratingShielding, true);

        Assert.False(doorOn.Success);
        Assert.Contains("屏蔽", doorOn.Message, StringComparison.Ordinal);
        Assert.False(gratingOn.Success);
        Assert.NotEqual(true, world.Motion.ReadDo(ShieldOutputs.SafetyDoorShielding));
    }

    [Fact]
    public async Task Axis_cylinder_and_output_operations_run_when_the_gate_is_open()
    {
        await using var world = await DebugWorld.CreateAsync();

        Assert.True((await world.Debug.EnableAsync("AbsAxis")).Success);
        Assert.True(world.Motion.GetAxisStatus("AbsAxis")!.Enabled);

        Assert.True((await world.Debug.HomeAsync("AbsAxis")).Success);
        Assert.True(world.Motion.IsAxisHomed("AbsAxis"));

        Assert.True((await world.Debug.SetZeroAsync("AbsAxis", persistAxisJson: false)).Success);
        var pulseZero = await world.Debug.SetZeroAsync("PulseAxis", persistAxisJson: false);
        Assert.False(pulseZero.Success);

        world.Motion.SetAxisState("AbsAxis", alarm: true);
        Assert.True((await world.Debug.ClearFaultAsync("AbsAxis")).Success);
        Assert.False(world.Motion.GetAxisStatus("AbsAxis")!.Alarm);
        Assert.True((await world.Debug.ClearAllFaultsAsync()).Success);

        Assert.True((await world.Debug.MoveRelativeAsync("AbsAxis", 3, 20)).Success);
        Assert.True(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
        Assert.True((await world.Debug.StopAllMotorsAsync()).Success);

        Assert.True((await world.Debug.CylinderExtendAsync("Clamp")).Success);
        Assert.Equal(true, world.Motion.GetCylinderStatus("Clamp")!.Extended);
        Assert.True((await world.Debug.CylinderRetractAsync("Clamp")).Success);
        Assert.Equal(true, world.Motion.GetCylinderStatus("Clamp")!.Retracted);
        Assert.True((await world.Debug.CylinderActAsync("Clamp")).Success);

        Assert.True((await world.Debug.WriteOutputAsync("ClampExtend", true)).Success);
        Assert.Equal(true, world.Motion.ReadDo("ClampExtend"));
        Assert.True(world.Debug.GetGate().MotionAllowed);
    }

    [Fact]
    public async Task Batch_holds_the_find_lock_during_the_safety_move()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await world.Motion.HomeAxisAsync("EcAxis")).Success);
        world.Motion.HoldWaitedMoves = true;

        var batch = world.Debug.RunFindTravelBatchAsync(SafetyThenTarget());
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("EcAxis")?.Moving == true);

        Assert.Contains("寻限位", world.Debug.GetGate().Message, StringComparison.Ordinal);
        var jog = await world.Debug.JogStartAsync("PulseAxis", JogDirection.Positive, 10);
        Assert.False(jog.Success);
        Assert.Contains("寻限位", jog.Message, StringComparison.Ordinal);

        world.Motion.HoldWaitedMoves = false;
        world.Motion.ReleaseWaitedMoves();
        var result = await batch;
        Assert.True(result.Success, result.Message);
        Assert.True(world.Debug.GetGate().MotionAllowed);
    }

    [Fact]
    public async Task Unsafe_signal_aborts_the_batch_and_stops_the_safety_move()
    {
        await using var world = await DebugWorld.CreateAsync(
            delay: (span, token) => Task.Delay(span, token));
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await world.Motion.HomeAxisAsync("EcAxis")).Success);
        world.Motion.HoldWaitedMoves = true;

        var batch = world.Debug.RunFindTravelBatchAsync(SafetyThenTarget());
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("EcAxis")?.Moving == true);
        world.Motion.EmergencyStop = true;

        var result = await batch;
        Assert.False(result.Success);
        Assert.Contains("急停", result.Message, StringComparison.Ordinal);
        Assert.False(world.Motion.GetAxisStatus("EcAxis")!.Moving);
    }

    [Fact]
    public async Task Batch_safety_stop_escalates_when_stop_all_returns_failure()
    {
        await using var world = await DebugWorld.CreateAsync(
            delay: (span, token) => Task.Delay(span, token));
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await world.Motion.HomeAxisAsync("EcAxis")).Success);
        world.Motion.HoldWaitedMoves = true;

        var batch = world.Debug.RunFindTravelBatchAsync(SafetyThenTarget());
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("EcAxis")?.Moving == true);
        world.Motion.StatusReadFailures = MotionLimits.StatusReadFailureLimit;
        world.Motion.EmergencyStop = true;

        var result = await batch;
        Assert.False(result.Success);
        Assert.True(world.Motion.EmergencyStopCalls > 0);
    }

    [Fact]
    public async Task Stop_during_the_safety_move_stops_the_axis()
    {
        await using var world = await DebugWorld.CreateAsync();
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await world.Motion.HomeAxisAsync("EcAxis")).Success);
        world.Motion.HoldWaitedMoves = true;

        var batch = world.Debug.RunFindTravelBatchAsync(SafetyThenTarget());
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("EcAxis")?.Moving == true);

        var stopped = await world.Debug.StopAllMotorsAsync();
        Assert.True(stopped.Success, stopped.Message);
        var result = await batch;
        Assert.False(result.Success);
        Assert.True(result.Stopped);
        Assert.False(world.Motion.GetAxisStatus("EcAxis")!.Moving);
    }

    [Fact]
    public async Task Batch_unconfirmed_stop_escalates_to_emergency_stop()
    {
        await using var world = await DebugWorld.CreateAsync(
            delay: (span, token) => Task.Delay(span, token));
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await world.Motion.HomeAxisAsync("EcAxis")).Success);
        world.Motion.HoldWaitedMoves = true;
        world.Motion.UnconfirmedStopAxes.Add("EcAxis");

        var batch = world.Debug.RunFindTravelBatchAsync(SafetyThenTarget());
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("EcAxis")?.Moving == true);
        world.Motion.EmergencyStop = true;

        var result = await batch;
        Assert.False(result.Success);
        Assert.True(world.Motion.EmergencyStopCalls > 0);
        Assert.Contains("急停", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Move_absolute_and_wait_escalates_unconfirmed_stop_without_retrying()
    {
        await using var world = await DebugWorld.CreateAsync();
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);
        world.Motion.UnconfirmedMoveAxes.Add("AbsAxis");

        var moved = await world.Debug.MoveAbsoluteAndWaitAsync("AbsAxis", 2, "Move");

        Assert.False(moved.Success);
        Assert.Equal(1, world.Motion.EmergencyStopCalls);
        Assert.Equal(0, world.Motion.StopAxisCalls);
        Assert.Contains("急停", moved.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_precheck_refuses_unhomed_axes_before_any_motion()
    {
        await using var world = await DebugWorld.CreateAsync();
        Assert.True((await world.Motion.HomeAxisAsync("EcAxis")).Success);

        var result = await world.Debug.RunFindTravelBatchAsync(SafetyThenTarget());

        Assert.False(result.Success);
        Assert.Contains("未回零", result.Message, StringComparison.Ordinal);
        Assert.False(world.Motion.GetAxisStatus("EcAxis")!.Moving);
        Assert.False(world.Motion.TryGetLastSearch("AbsAxis", out _, out _));
    }

    [Fact]
    public async Task Batch_returns_each_sought_axis_to_its_start_position()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("AbsAxis", -40, 60);
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        FindTravelAxisResult? reported = null;
        var result = await world.Debug.RunFindTravelBatchAsync(
            new FindTravelBatchRequest
            {
                Steps =
                [
                    new FindTravelBatchStep
                    {
                        Targets = [new FindTravelTarget { AxisName = "AbsAxis", SpeedName = "Move" }],
                    },
                ],
            },
            axis => reported = axis);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(reported);
        Assert.Equal(-38, reported!.Start);
        Assert.Equal(58, reported.End);
        Assert.Equal(-38, world.Motion.GetAxisStatus("AbsAxis")!.CommandPosition);
        Assert.Equal(JogDirection.Negative, world.Motion.JogCalls[0].Direction);
        Assert.True(world.Debug.GetGate().MotionAllowed);

        var standalone = await world.Debug.FindAxisTravelAsync("AbsAxis");
        Assert.True(standalone.Success, standalone.Message);
    }

    [Fact]
    public async Task Batch_returns_to_the_selected_start_when_home_is_near_the_positive_side()
    {
        await using var world = await DebugWorld.CreateAsync();
        world.Motion.AutoHitLimitsOnJog = true;
        world.Motion.SetStroke("PulseAxis", -20, 80);
        world.Motion.UpdateAxisInfo("PulseAxis", axis => axis with
        {
            HomeDirection = 1,
            HomePosition = 70,
            IsAbsEncoder = false,
        });
        Assert.True((await world.Motion.HomeAxisAsync("PulseAxis")).Success);

        FindTravelAxisResult? reported = null;
        var result = await world.Debug.RunFindTravelBatchAsync(
            new FindTravelBatchRequest
            {
                Steps =
                [
                    new FindTravelBatchStep
                    {
                        Targets = [new FindTravelTarget { AxisName = "PulseAxis", SpeedName = "Move" }],
                    },
                ],
            },
            axis => reported = axis);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(reported);
        Assert.Equal(78, reported!.Start);
        Assert.Equal(-18, reported.End);
        Assert.Equal(78, world.Motion.GetAxisStatus("PulseAxis")!.CommandPosition);
    }

    [Fact]
    public async Task Safety_axis_is_not_searched()
    {
        await using var world = await DebugWorld.CreateAsync(safetyAxis: "AbsAxis");
        world.Motion.AutoHitLimitsOnJog = true;
        Assert.True((await world.Motion.HomeAxisAsync("AbsAxis")).Success);

        var found = await world.Debug.FindAxisTravelAsync("AbsAxis");

        Assert.False(found.Success);
        Assert.Contains("安全轴", found.Message, StringComparison.Ordinal);
    }

    private static FindTravelBatchRequest SafetyThenTarget() =>
        new()
        {
            Steps =
            [
                new FindTravelBatchStep
                {
                    SafetyAxes =
                    [
                        new FindTravelSafetyMove { AxisName = "EcAxis", SafePos = 3, SpeedName = "Move" },
                    ],
                    Targets = [new FindTravelTarget { AxisName = "AbsAxis", SpeedName = "Move" }],
                },
            ],
        };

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

        throw new TimeoutException("等待调试互锁状态超时。");
    }

    private sealed class DebugWorld : IAsyncDisposable
    {
        private readonly TempProgram _program;

        private DebugWorld(
            TempProgram program,
            FakeMotionAdapter motion,
            FakeAgingEngine engine,
            AlarmService alarms,
            AxisTravelStore travel,
            DebugService debug)
        {
            _program = program;
            Motion = motion;
            Engine = engine;
            Alarms = alarms;
            Travel = travel;
            Debug = debug;
        }

        public FakeMotionAdapter Motion { get; }

        public FakeAgingEngine Engine { get; }

        public AlarmService Alarms { get; }

        public AxisTravelStore Travel { get; }

        public DebugService Debug { get; }

        public string TravelPath => AppPaths.Combine(_program.Path, AppPaths.AxisTravelFile);

        public static async Task<DebugWorld> CreateAsync(
            bool connect = true,
            bool doorEnabled = false,
            bool gratingEnabled = false,
            string? safetyAxis = null,
            Func<TimeSpan, CancellationToken, Task>? delay = null,
            IOperationLog? operationLog = null,
            bool hasMachineSetting = true)
        {
            var program = new TempProgram();
            var projection = WithSafetyFlags(
                ConfigHardwareFixture.ReadProjection(),
                doorEnabled,
                gratingEnabled,
                hasMachineSetting);
            var motion = new FakeMotionAdapter(projection);
            if (connect)
            {
                var connected = await motion.ConnectAsync();
                Assert.True(connected.Success, connected.Message);
            }

            var engine = new FakeAgingEngine();
            var alarms = new AlarmService();
            var travel = new AxisTravelStore(program.Path);
            StubRecipeStore? recipes = null;
            if (safetyAxis is not null)
            {
                recipes = new StubRecipeStore();
                recipes.Config.Tasks.Add(new BurnInTask
                {
                    TaskName = "安全",
                    SafeAxes = [new BurnInAxis { AxisName = safetyAxis }],
                });
            }

            var debug = new DebugService(
                motion,
                engine,
                alarms,
                travel,
                operationLog,
                recipes: recipes,
                delay: delay ?? ((_, _) => Task.CompletedTask));
            return new DebugWorld(program, motion, engine, alarms, travel, debug);
        }

        public async ValueTask DisposeAsync()
        {
            if (Motion.IsConnected)
            {
                await Motion.DisconnectAsync();
            }

            _program.Dispose();
        }

        private static MotionConfigProjection WithSafetyFlags(
            MotionConfigProjection source,
            bool doorEnabled,
            bool gratingEnabled,
            bool hasMachineSetting) =>
            new()
            {
                AutoOpen = source.AutoOpen,
                Machine = source.Machine,
                IsDoorEnable = doorEnabled,
                IsGratingEnable = gratingEnabled,
                HasMachineSetting = hasMachineSetting,
                Axes = source.Axes,
                Speeds = source.Speeds,
                DigitalInputs = source.DigitalInputs,
                DigitalOutputs = source.DigitalOutputs,
                Cylinders = source.Cylinders,
                AxisGroups = source.AxisGroups,
            };
    }

    private sealed class StubRecipeStore : IBurnInConfigStore
    {
        public BurnInConfig Config { get; } = new();

        public BurnInLoadResult Load() => BurnInLoadResult.LoadedFromDisk(Config);

        public Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Ok());
    }

    private sealed class TempProgram : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("agingtool-debug-");

        public string Path => _directory.FullName;

        public void Dispose()
        {
            try
            {
                _directory.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class RecordingOperationLog : IOperationLog
    {
        public List<OperationLogWrite> Entries { get; } = [];

        public void Record(OperationLogWrite entry) => Entries.Add(entry);

        public AuditQueryResult Query(AuditQuery query) => new([], AuditIntegrity.Ok);

        public Task<AuditQueryResult> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(Query(query));

        public Task<OperationResult> ExportCsvAsync(
            AuditQuery query,
            string filePath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Ok());

        public AuditIntegrity Verify(DateOnly day) => AuditIntegrity.Ok;

        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
