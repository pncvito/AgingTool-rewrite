using System.Diagnostics;
using AgingTool.Modules.Aging;
using AgingTool.Modules.Alarm;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Safety;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class SafetyMonitorTests
{
    [Fact]
    public async Task Scan_does_nothing_until_the_card_is_connected()
    {
        await using var world = await SafetyWorld.CreateAsync(connect: false);
        world.Motion.EmergencyStop = true;

        await world.ScanAsync();

        Assert.Empty(world.Engine.Calls);
        Assert.Empty(world.Alarms.Active);
        Assert.False(world.Motion.IsConnected);
    }

    [Fact]
    public async Task StartAsync_begins_scanning_after_connect_and_StopAsync_turns_outputs_off()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        await world.Monitor.StartAsync(CancellationToken.None);

        await WaitUntilAsync(() => world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight) == true);

        await world.Monitor.StopAsync(CancellationToken.None);

        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorYellowLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorRedLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.Buzzer));
    }

    [Fact]
    public async Task Emergency_stop_acts_on_the_first_scan_without_debounce()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.EmergencyStop = true;

        await world.ScanAsync();

        Assert.Contains(nameof(FakeAgingEngine.AbortAsync), world.Engine.Calls);
        Assert.Equal(["急停"], world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.EmergencyStop));
        Assert.Equal(AlarmSeverity.Critical, SeverityOf(world.Alarms, AlarmCode.EmergencyStop));
        Assert.False(AxisMoving(world.Motion));
    }

    [Fact]
    public async Task Other_signals_need_three_identical_samples()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.SafetyStop = true;

        await world.ScanAsync();
        await world.ScanAsync();
        Assert.DoesNotContain(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);

        await world.ScanAsync();
        Assert.Contains(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);
    }

    [Fact]
    public async Task Debounce_resets_when_the_sample_jitters()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.SafetyStop = true;
        await world.ScanAsync();
        await world.ScanAsync();

        world.Motion.SafetyStop = false;
        await world.ScanAsync();

        world.Motion.SafetyStop = true;
        await world.ScanAsync();
        await world.ScanAsync();
        Assert.DoesNotContain(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);

        await world.ScanAsync();
        Assert.Contains(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);
    }

    [Fact]
    public async Task Safety_circuit_open_aborts_estops_and_raises_after_debounce()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.SafetyCircuitOpen = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount - 1);
        Assert.False(world.Alarms.IsActive(AlarmCode.SafetyInterlock));

        await world.ScanAsync();
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyInterlock));
        Assert.Equal(["安全回路断开"], world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Missing_safety_circuit_input_is_not_monitored()
    {
        await using var world = await SafetyWorld.CreateAsync(includeCircuit: false);
        world.Engine.State = AgingEngineState.Running;
        world.Motion.SafetyCircuitOpen = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.False(world.Alarms.IsActive(AlarmCode.SafetyInterlock));
        Assert.Empty(world.Engine.AbortReasons);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
    }

    [Theory]
    [InlineData(AgingEngineState.Idle)]
    [InlineData(AgingEngineState.Running)]
    [InlineData(AgingEngineState.Stopped)]
    [InlineData(AgingEngineState.Faulted)]
    [InlineData(AgingEngineState.Prechecking)]
    public async Task Start_button_does_not_resume_unless_paused(AgingEngineState state)
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = state;
        world.Motion.SafetyStart = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.DoesNotContain(nameof(FakeAgingEngine.ResumeAsync), world.Engine.Calls);
        Assert.DoesNotContain(nameof(FakeAgingEngine.StartAsync), world.Engine.Calls);
        Assert.Equal(state, world.Engine.State);
    }

    [Fact]
    public async Task Start_button_resumes_only_when_paused()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Paused;
        world.Motion.SafetyStart = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount - 1);
        Assert.DoesNotContain(nameof(FakeAgingEngine.ResumeAsync), world.Engine.Calls);

        await world.ScanAsync();
        Assert.Equal([nameof(FakeAgingEngine.ResumeAsync)], world.Engine.Calls);
        Assert.Equal(AgingEngineState.Running, world.Engine.State);
    }

    [Fact]
    public async Task Stop_button_stops_aging_after_debounce()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.SafetyStop = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Contains(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);
        Assert.DoesNotContain(nameof(FakeAgingEngine.AbortAsync), world.Engine.Calls);
    }

    [Fact]
    public async Task Reset_button_clears_alarms_after_debounce()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Error, "轴报警");
        world.Motion.SafetyReset = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount - 1);
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));

        await world.ScanAsync();
        Assert.False(world.Alarms.IsActive(AlarmCode.AxisAlarm));
        Assert.Empty(world.Alarms.Active);
    }

    [Fact]
    public async Task Reset_then_held_estop_raises_the_alarm_again()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Motion.EmergencyStop = true;
        await world.ScanAsync();
        Assert.True(world.Alarms.IsActive(AlarmCode.EmergencyStop));

        world.Alarms.ClearAll();
        Assert.False(world.Alarms.IsActive(AlarmCode.EmergencyStop));

        await world.ScanAsync();
        Assert.True(world.Alarms.IsActive(AlarmCode.EmergencyStop));
    }

    [Theory]
    [InlineData(AgingEngineState.Running)]
    [InlineData(AgingEngineState.Paused)]
    [InlineData(AgingEngineState.Prechecking)]
    public async Task Door_open_aborts_while_aging(AgingEngineState state)
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = state;
        world.Motion.DoorOpen = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Equal(["安全门打开：Door"], world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
        Assert.DoesNotContain(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);
    }

    [Fact]
    public async Task Door_open_while_idle_decelerates_axes_and_raises()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        await world.Motion.JogAsync("AbsAxis", JogDirection.Positive, 10);
        Assert.True(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
        world.Motion.DoorOpen = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Empty(world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("AbsAxis")!.Moving == false);
    }

    [Fact]
    public async Task Idle_door_open_still_stops_later_axes_when_the_first_stop_fails()
    {
        await using var world = await SafetyWorld.CreateAsync(twoAxes: true);
        world.Engine.State = AgingEngineState.Idle;
        await world.Motion.JogAsync("AbsAxis", JogDirection.Positive, 10);
        await world.Motion.JogAsync("EcAxis", JogDirection.Positive, 10);
        world.Motion.UnconfirmedStopAxes.Add("AbsAxis");
        world.Motion.DoorOpen = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
        await WaitUntilAsync(() => world.Motion.EmergencyStopCalls > 0);
        Assert.False(world.Motion.GetAxisStatus("AbsAxis")!.Moving);
        Assert.False(world.Motion.GetAxisStatus("EcAxis")!.Moving);
    }

    [Fact]
    public async Task Shielded_door_still_trips()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.DoorOpen = true;
        world.Motion.DoorShield = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Equal(["安全门打开：Door"], world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
    }

    [Fact]
    public async Task Disabled_door_detection_does_not_trip()
    {
        await using var world = await SafetyWorld.CreateAsync(doorEnable: false);
        world.Engine.State = AgingEngineState.Running;
        world.Motion.DoorOpen = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Empty(world.Engine.AbortReasons);
        Assert.False(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
    }

    [Theory]
    [InlineData(AgingEngineState.Running)]
    [InlineData(AgingEngineState.Paused)]
    public async Task Grating_blocked_aborts_while_aging(AgingEngineState state)
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = state;
        world.Motion.GratingBlocked = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Equal(["安全光栅被遮挡"], world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyGratingBlocked));
    }

    [Fact]
    public async Task Grating_blocked_while_idle_decelerates_axes_and_raises()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        await world.Motion.JogAsync("AbsAxis", JogDirection.Positive, 10);
        world.Motion.GratingBlocked = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Empty(world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyGratingBlocked));
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("AbsAxis")!.Moving == false);
    }

    [Fact]
    public async Task Shielded_grating_still_trips()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.GratingBlocked = true;
        world.Motion.GratingShield = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Equal(["安全光栅被遮挡"], world.Engine.AbortReasons);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyGratingBlocked));
    }

    [Fact]
    public async Task Entering_running_with_a_held_door_aborts()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Motion.DoorOpen = true;
        await world.ScanTimesAsync(SafetyLimits.DebounceCount);
        Assert.Empty(world.Engine.AbortReasons);

        world.Engine.State = AgingEngineState.Running;
        await world.ScanAsync();

        Assert.Equal(["安全门打开：Door"], world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Five_read_failures_abort_and_raise_critical_then_five_successes_clear()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.FailSafetyRead = true;

        await world.ScanTimesAsync(SafetyLimits.SafetyReadFailureLimit - 1);
        Assert.False(world.Alarms.IsActive(AlarmCode.SafetyReadFailed));
        Assert.Empty(world.Engine.AbortReasons);

        await world.ScanAsync();
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyReadFailed));
        Assert.Equal(AlarmSeverity.Critical, SeverityOf(world.Alarms, AlarmCode.SafetyReadFailed));
        Assert.Equal(["安全输入连续读取失败"], world.Engine.AbortReasons);

        world.Motion.FailSafetyRead = false;
        world.Engine.State = AgingEngineState.Faulted;
        await world.ScanTimesAsync(SafetyLimits.SafetyReadRecoveryCount - 1);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyReadFailed));

        await world.ScanAsync();
        Assert.False(world.Alarms.IsActive(AlarmCode.SafetyReadFailed));
    }

    [Fact]
    public async Task Failed_reads_while_idle_abort_when_precheck_starts_and_reads_still_fail()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Motion.FailSafetyRead = true;

        await world.ScanTimesAsync(SafetyLimits.SafetyReadFailureLimit + 2);
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyReadFailed));
        Assert.Empty(world.Engine.AbortReasons);

        world.Engine.State = AgingEngineState.Prechecking;
        await world.ScanAsync();

        Assert.Equal(["安全输入连续读取失败"], world.Engine.AbortReasons);
        Assert.Equal(AgingEngineState.Faulted, world.Engine.State);

        await world.ScanAsync();
        Assert.Equal(["安全输入连续读取失败"], world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Reconnect_clears_the_read_failure_latch_so_a_later_session_can_abort()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.FailSafetyRead = true;
        await world.ScanTimesAsync(SafetyLimits.SafetyReadFailureLimit);
        Assert.Equal(["安全输入连续读取失败"], world.Engine.AbortReasons);

        Assert.True((await world.Motion.DisconnectAsync()).Success);
        await world.ScanAsync();
        Assert.True((await world.Motion.ConnectAsync()).Success);

        world.Engine.State = AgingEngineState.Running;
        world.Engine.AbortReasons.Clear();
        world.Engine.Calls.Clear();
        world.Motion.FailSafetyRead = true;

        await world.ScanTimesAsync(SafetyLimits.SafetyReadFailureLimit - 1);
        Assert.Empty(world.Engine.AbortReasons);

        await world.ScanAsync();
        Assert.Equal(["安全输入连续读取失败"], world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Stop_button_is_ignored_while_already_stopping()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Stopping;
        world.Motion.SafetyStop = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.DoesNotContain(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);
    }

    [Fact]
    public async Task Reconnect_rewrites_tower_outputs_immediately()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        await world.ScanAsync();
        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));

        Assert.True((await world.Motion.DisconnectAsync()).Success);
        await world.ScanAsync();
        Assert.True((await world.Motion.ConnectAsync()).Success);
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorRedLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.Buzzer));

        await world.ScanAsync();
        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorRedLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.Buzzer));
    }

    [Fact]
    public async Task Manual_disconnect_does_not_raise_communication_lost()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        await world.ScanAsync();

        Assert.True((await world.Motion.DisconnectAsync()).Success);
        await world.ScanAsync();

        Assert.False(world.Alarms.IsActive(AlarmCode.CommunicationLost));
        Assert.Empty(world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Heartbeat_runs_inside_the_scan_loop_about_once_a_second()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Motion.FailHeartbeat = true;

        await world.ScanTimesAsync(SafetyLimits.LinkCheckEveryScans - 1);
        Assert.True(world.Motion.IsConnected);

        await world.ScanAsync();
        Assert.True(world.Motion.IsConnected);

        await world.ScanTimesAsync(SafetyLimits.LinkCheckEveryScans);
        Assert.True(world.Motion.IsConnected);

        await world.ScanTimesAsync(SafetyLimits.LinkCheckEveryScans);
        Assert.False(world.Motion.IsConnected);
        Assert.True(world.Alarms.IsActive(AlarmCode.CommunicationLost));
    }

    [Fact]
    public async Task Manual_disconnect_while_idle_does_not_raise()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        await world.ScanAsync();
        Assert.True((await world.Motion.DisconnectAsync()).Success);

        await world.ScanAsync();

        Assert.False(world.Alarms.IsActive(AlarmCode.CommunicationLost));
        Assert.Empty(world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Link_failure_aborts_aging_and_raises_communication_lost()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        await world.ScanAsync();

        world.Motion.FailLink();
        await world.ScanAsync();

        Assert.True(world.Alarms.IsActive(AlarmCode.CommunicationLost));
        Assert.Equal(AlarmSeverity.Critical, SeverityOf(world.Alarms, AlarmCode.CommunicationLost));
        Assert.Equal(["运动控制卡通讯中断"], world.Engine.AbortReasons);
    }

    [Fact]
    public async Task Running_without_critical_alarm_writes_green_light()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;

        await world.ScanAsync();

        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorYellowLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorRedLight));
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.Buzzer));
    }

    [Fact]
    public async Task Custom_and_none_inputs_are_ignored()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.SetInput("ClampExtended", true);

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        Assert.Empty(world.Engine.Calls);
        Assert.Empty(world.Alarms.Active);
    }

    [Fact]
    public async Task Emergency_stop_scan_returns_before_abort_finishes_and_retries_failed_estop()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Engine.AbortHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.FailEmergencyStop = true;
        world.Motion.EmergencyStop = true;

        var scan = world.ScanAsync();
        await scan.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Contains(nameof(FakeAgingEngine.AbortAsync), world.Engine.Calls);
        Assert.Equal(1, world.Motion.EmergencyStopCalls);
        Assert.True(world.Alarms.IsActive(AlarmCode.EmergencyStopCommandFailed));

        world.Motion.FailEmergencyStop = false;
        await world.ScanAsync();
        Assert.Equal(2, world.Motion.EmergencyStopCalls);
        Assert.False(AxisMoving(world.Motion));

        world.Engine.AbortHold.SetResult();
        await WaitUntilAsync(() => world.Engine.State == AgingEngineState.Faulted);
    }

    [Fact]
    public async Task Door_and_grating_alarms_are_warning_when_idle_and_critical_while_aging()
    {
        await using var idle = await SafetyWorld.CreateAsync();
        idle.Engine.State = AgingEngineState.Idle;
        idle.Motion.DoorOpen = true;
        await idle.ScanTimesAsync(SafetyLimits.DebounceCount);
        Assert.Equal(AlarmSeverity.Warning, SeverityOf(idle.Alarms, AlarmCode.SafetyDoorOpen));
        Assert.Contains("Door", idle.Alarms.Active.Single(alarm => alarm.Code == AlarmCode.SafetyDoorOpen).Message, StringComparison.Ordinal);

        idle.Motion.DoorOpen = false;
        idle.Motion.GratingBlocked = true;
        await idle.ScanTimesAsync(SafetyLimits.DebounceCount);
        Assert.Equal(AlarmSeverity.Warning, SeverityOf(idle.Alarms, AlarmCode.SafetyGratingBlocked));

        await using var aging = await SafetyWorld.CreateAsync();
        aging.Engine.State = AgingEngineState.Running;
        aging.Motion.DoorOpen = true;
        await aging.ScanTimesAsync(SafetyLimits.DebounceCount);
        Assert.Equal(AlarmSeverity.Critical, SeverityOf(aging.Alarms, AlarmCode.SafetyDoorOpen));
        Assert.Equal(0, aging.Motion.EmergencyStopCalls);
    }

    [Fact]
    public async Task Resetting_does_not_raise_communication_lost()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        await world.ScanAsync();

        world.Motion.HoldResetting = true;
        Assert.True((await world.Motion.ResetAsync()).Success);
        Assert.Equal(MotionConnectionState.Resetting, world.Motion.ConnectionState);

        await world.ScanAsync();

        Assert.False(world.Alarms.IsActive(AlarmCode.CommunicationLost));
        Assert.Empty(world.Engine.AbortReasons);

        world.Motion.CompleteReset();
        await world.ScanAsync();
        Assert.True(world.Motion.IsConnected);
        Assert.False(world.Alarms.IsActive(AlarmCode.CommunicationLost));
    }

    [Fact]
    public async Task Idle_door_stop_and_stop_button_do_not_block_the_scan()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        await world.Motion.JogAsync("AbsAxis", JogDirection.Positive, 10);
        world.Motion.StopAllHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.DoorOpen = true;

        var scan = world.ScanTimesAsync(SafetyLimits.DebounceCount);
        await scan.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(world.Motion.GetAxisStatus("AbsAxis")!.Moving);

        world.Motion.StopAllHold.SetResult();
        await WaitUntilAsync(() => world.Motion.GetAxisStatus("AbsAxis")!.Moving == false);

        world.Motion.DoorOpen = false;
        await world.ScanTimesAsync(SafetyLimits.DebounceCount);
        world.Engine.State = AgingEngineState.Running;
        world.Engine.StopHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.SafetyStop = true;
        await world.ScanTimesAsync(SafetyLimits.DebounceCount - 1);
        var stopScan = world.ScanAsync();
        await stopScan.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains(nameof(FakeAgingEngine.StopAsync), world.Engine.Calls);
        world.Engine.StopHold.SetResult();
    }

    [Fact]
    public async Task Emergency_stop_during_an_in_flight_abort_still_re_stops_after_abort()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Engine.AbortHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.DoorOpen = true;
        await world.ScanTimesAsync(SafetyLimits.DebounceCount);
        Assert.Contains(nameof(FakeAgingEngine.AbortAsync), world.Engine.Calls);
        var before = world.Motion.EmergencyStopCalls;

        world.Motion.EmergencyStop = true;
        await world.ScanAsync();
        Assert.True(world.Motion.EmergencyStopCalls > before);

        world.Engine.AbortHold.SetResult();
        await WaitUntilAsync(() => world.Motion.EmergencyStopCalls > before + 1);
    }

    [Fact]
    public async Task Door_alarm_is_kept_when_the_raw_door_list_jitters()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Motion.DoorOpen = true;
        await world.ScanTimesAsync(SafetyLimits.DebounceCount);
        var first = world.Alarms.Active.Single(alarm => alarm.Code == AlarmCode.SafetyDoorOpen);
        var raisedAt = first.RaisedAt;
        var message = first.Message;

        world.Motion.DoorOpen = false;
        await world.ScanAsync();
        var kept = world.Alarms.Active.Single(alarm => alarm.Code == AlarmCode.SafetyDoorOpen);
        Assert.Equal(message, kept.Message);
        Assert.Equal(raisedAt, kept.RaisedAt);

        world.Alarms.ClearAll();
        await world.ScanAsync();
        Assert.False(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
    }

    [Fact]
    public async Task Door_rising_edge_raises_even_when_the_raw_list_is_empty()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Motion.DoorOpen = true;
        world.Motion.DoorOpenWithoutNames = true;

        await world.ScanTimesAsync(SafetyLimits.DebounceCount);

        var alarm = world.Alarms.Active.Single(item => item.Code == AlarmCode.SafetyDoorOpen);
        Assert.Equal("安全门打开", alarm.Message);
        Assert.Equal(AlarmSeverity.Warning, alarm.Severity);
    }

    [Fact]
    public async Task StopAsync_drain_honors_cancellation_so_shutdown_can_continue()
    {
        await using var world = await SafetyWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Motion.StopAllHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        world.Motion.DoorOpen = true;
        await world.ScanTimesAsync(SafetyLimits.DebounceCount);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var started = Stopwatch.StartNew();
        await world.Monitor.StopAsync(cts.Token);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2));
        world.Motion.StopAllHold.SetResult();
    }

    private static AlarmSeverity SeverityOf(IAlarmService alarms, AlarmCode code) =>
        alarms.Active.Single(alarm => alarm.Code == code).Severity;

    private static bool AxisMoving(FakeMotionAdapter motion) =>
        motion.ReadAxisStatuses().Any(axis => axis.Moving);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    private sealed class SafetyWorld : IAsyncDisposable
    {
        private SafetyWorld(
            FakeMotionAdapter motion,
            FakeAgingEngine engine,
            AlarmService alarms,
            TowerLightService tower,
            SafetyMonitor monitor,
            MutableClock clock)
        {
            Motion = motion;
            Engine = engine;
            Alarms = alarms;
            Tower = tower;
            Monitor = monitor;
            Clock = clock;
        }

        public FakeMotionAdapter Motion { get; }

        public FakeAgingEngine Engine { get; }

        public AlarmService Alarms { get; }

        public TowerLightService Tower { get; }

        public SafetyMonitor Monitor { get; }

        public MutableClock Clock { get; }

        public static async Task<SafetyWorld> CreateAsync(
            bool connect = true,
            bool includeCircuit = true,
            bool doorEnable = true,
            bool gratingEnable = true,
            bool twoAxes = false)
        {
            var motion = new FakeMotionAdapter(SafetyWorldConfig(includeCircuit, doorEnable, gratingEnable, twoAxes));
            if (connect)
            {
                var connected = await motion.ConnectAsync();
                Assert.True(connected.Success, connected.Message);
                await motion.EnableAxisAsync("AbsAxis");
                if (twoAxes)
                {
                    await motion.EnableAxisAsync("EcAxis");
                }
            }

            var engine = new FakeAgingEngine();
            var alarms = new AlarmService();
            var clock = new MutableClock();
            var tower = new TowerLightService(motion, alarms, engine, clock, logger: null);
            var monitor = new SafetyMonitor(motion, engine, alarms, tower, clock, logger: null);
            return new SafetyWorld(motion, engine, alarms, tower, monitor, clock);
        }

        public Task ScanAsync() => Monitor.ScanOnceAsync();

        public async Task ScanTimesAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                await ScanAsync();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Monitor.StopAsync(CancellationToken.None);
        }
    }

    internal sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public void Advance(TimeSpan delta) => Now += delta;
    }

    private static MotionConfigProjection SafetyWorldConfig(
        bool includeCircuit,
        bool doorEnable,
        bool gratingEnable,
        bool twoAxes = false)
    {
        var inputs = new List<DiInfo>
        {
            new() { Name = "EStop", Channel = 0, Func = DiFuncType.EStop },
            new() { Name = "Start", Channel = 2, Func = DiFuncType.Start },
            new() { Name = "Stop", Channel = 3, Func = DiFuncType.Stop },
            new() { Name = "Reset", Channel = 4, Func = DiFuncType.Reset },
            new() { Name = "Door", Channel = 5, Func = DiFuncType.Door },
            new() { Name = "Grating", Channel = 6, Func = DiFuncType.Grating },
            new() { Name = "ClampExtended", Channel = 7, Func = DiFuncType.Custom },
            new() { Name = "Spare", Channel = 8, Func = DiFuncType.None },
        };
        if (includeCircuit)
        {
            inputs.Insert(1, new DiInfo { Name = SafetyInputNames.SafetyCircuitStatus, Channel = 1 });
        }

        return new MotionConfigProjection
        {
            IsDoorEnable = doorEnable,
            IsGratingEnable = gratingEnable,
            HasMachineSetting = true,
            Axes = twoAxes
            ?
            [
                new AxisInfo { Name = "AbsAxis", Channel = 0, HomeKind = AxisHomeKind.AbsoluteEncoder, HomeOrder = 1 },
                new AxisInfo { Name = "EcAxis", Channel = 1, HomeKind = AxisHomeKind.EtherCatServo, HomeOrder = 2 },
            ]
            :
            [
                new AxisInfo { Name = "AbsAxis", Channel = 0, HomeKind = AxisHomeKind.AbsoluteEncoder, HomeOrder = 1 },
            ],
            Speeds = [new SpeedProfile { Name = "WorkSpeed", MoveVel = 10, MaxVel = 20 }],
            DigitalInputs = inputs,
            DigitalOutputs =
            [
                new DoInfo { Name = ShieldOutputs.SafetyDoorShielding, Channel = 0 },
                new DoInfo { Name = ShieldOutputs.GratingShielding, Channel = 1 },
                new DoInfo { Name = TowerLightOutputs.TriColorGreenLight, Channel = 2 },
                new DoInfo { Name = TowerLightOutputs.TriColorYellowLight, Channel = 3 },
                new DoInfo { Name = TowerLightOutputs.TriColorRedLight, Channel = 4 },
                new DoInfo { Name = TowerLightOutputs.Buzzer, Channel = 5 },
            ],
        };
    }
}
