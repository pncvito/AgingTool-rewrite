using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class FakeMotionAdapterTests
{
    [Fact(Timeout = 5000)]
    public async Task Connect_exposes_the_projection_and_disconnect_hides_it()
    {
        var motion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection());
        Assert.Empty(motion.Config.Axes);
        Assert.False(motion.IsConnected);

        var connected = await motion.ConnectAsync();
        Assert.True(connected.Success, connected.Message);
        Assert.Equal(MotionConnectionState.Connected, motion.ConnectionState);
        Assert.Equal("1045-001", motion.Config.Machine.MachineId);
        Assert.Equal("EPIQC", motion.Config.Machine.Model);
        Assert.Equal("McBAC632E", motion.Config.Machine.ControllerType);
        Assert.Equal(3, motion.ReadAxisStatuses().Count);
        Assert.Null(motion.LastError);

        var disconnected = await motion.DisconnectAsync();
        Assert.True(disconnected.Success, disconnected.Message);
        Assert.Empty(motion.Config.Axes);
        Assert.False(motion.IsAxisHomed("AbsAxis"));
    }

    [Fact(Timeout = 5000)]
    public async Task Failed_connect_stays_unconnected_and_records_the_error()
    {
        var motion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection())
        {
            FailConnect = true,
        };
        var seen = new List<MotionConnectionState>();
        motion.ConnectionStateChanged += seen.Add;

        var connected = await motion.ConnectAsync();

        Assert.False(connected.Success);
        Assert.Equal(MotionConnectionState.Failed, motion.ConnectionState);
        Assert.False(motion.IsConnected);
        Assert.Empty(motion.Config.Axes);
        Assert.Equal([MotionConnectionState.Connecting, MotionConnectionState.Failed], seen);
        Assert.Contains("失败", motion.LastError, StringComparison.Ordinal);
    }

    [Fact(Timeout = 5000)]
    public async Task Reset_reports_resetting_then_connected_and_clears_home()
    {
        var motion = await ConnectAsync();
        Assert.True((await motion.HomeAxisAsync("AbsAxis")).Success);
        var duringReset = new List<(MotionConnectionState State, bool Connected, int Axes)>();
        motion.ConnectionStateChanged += state =>
            duringReset.Add((state, motion.IsConnected, motion.Config.Axes.Count));

        var reset = await motion.ResetAsync();

        Assert.True(reset.Success, reset.Message);
        Assert.Equal(
            [(MotionConnectionState.Resetting, false, 0), (MotionConnectionState.Connected, true, 3)],
            duringReset);
        Assert.False(motion.IsAxisHomed("AbsAxis"));
        Assert.True(motion.IsConnected);
    }

    [Fact(Timeout = 5000)]
    public async Task Three_heartbeat_failures_close_the_card_and_clear_home()
    {
        var motion = await ConnectAsync();
        Assert.True((await motion.HomeAxisAsync("AbsAxis")).Success);
        motion.FailHeartbeat = true;

        motion.PulseHeartbeat();
        motion.PulseHeartbeat();
        Assert.True(motion.IsConnected);
        Assert.True(motion.IsAxisHomed("AbsAxis"));
        Assert.Null(motion.LastError);

        motion.PulseHeartbeat();

        Assert.Equal(MotionConnectionState.Failed, motion.ConnectionState);
        Assert.False(motion.IsAxisHomed("AbsAxis"));
        Assert.Contains(MotionLimits.LinkFailLimit.ToString(), motion.LastError, StringComparison.Ordinal);
        motion.PulseHeartbeat();
        Assert.Equal(MotionConnectionState.Failed, motion.ConnectionState);

        motion.FailHeartbeat = false;
        Assert.True((await motion.ConnectAsync()).Success, "reconnect");
        Assert.False(motion.IsAxisHomed("AbsAxis"));
        Assert.Null(motion.LastError);
    }

    [Fact(Timeout = 5000)]
    public async Task Heartbeat_success_resets_the_consecutive_failure_count()
    {
        var motion = await ConnectAsync();
        motion.FailHeartbeat = true;
        motion.PulseHeartbeat();
        motion.PulseHeartbeat();
        motion.FailHeartbeat = false;
        motion.PulseHeartbeat();
        motion.FailHeartbeat = true;
        motion.PulseHeartbeat();
        motion.PulseHeartbeat();

        Assert.True(motion.IsConnected);
        motion.PulseHeartbeat();
        Assert.Equal(MotionConnectionState.Failed, motion.ConnectionState);
    }

    [Fact(Timeout = 5000)]
    public async Task Three_home_kinds_succeed_and_a_failed_home_does_not_mark_homed_or_move()
    {
        var motion = await ConnectAsync();
        var kinds = motion.Config.Axes.Select(axis => axis.HomeKind).ToHashSet();
        Assert.Equal(3, kinds.Count);
        Assert.Contains(AxisHomeKind.AbsoluteEncoder, kinds);
        Assert.Contains(AxisHomeKind.EtherCatServo, kinds);
        Assert.Contains(AxisHomeKind.Pulse, kinds);

        foreach (var axis in motion.Config.Axes)
        {
            var homed = await motion.HomeAxisAsync(axis.Name);
            Assert.True(homed.Success, axis.Name);
            Assert.True(motion.IsAxisHomed(axis.Name));
        }

        motion.SetAxisState("PulseAxis", commandPosition: 12.5, encoderPosition: 12.5, homed: true);
        motion.AxesThatFailHome.Add("PulseAxis");
        var failed = await motion.HomeAxisAsync("PulseAxis");

        Assert.False(failed.Success);
        Assert.False(motion.IsAxisHomed("PulseAxis"));
        var status = motion.GetAxisStatus("PulseAxis");
        Assert.NotNull(status);
        Assert.Equal(12.5, status.CommandPosition);
        Assert.Equal(12.5, status.EncoderPosition);
        Assert.True((await motion.HomeAxisAsync("AbsAxis")).Success);
    }

    [Fact(Timeout = 5000)]
    public async Task Home_batch_stops_on_the_first_failure()
    {
        var motion = await ConnectAsync();
        motion.AxesThatFailHome.Add("EcAxis");

        var batch = await motion.HomeAxesAsync(["AbsAxis", "EcAxis", "PulseAxis"]);
        var group = await motion.HomeGroupAsync("Carrier");

        Assert.False(batch.Success);
        Assert.True(motion.IsAxisHomed("AbsAxis"));
        Assert.False(motion.IsAxisHomed("EcAxis"));
        Assert.False(motion.IsAxisHomed("PulseAxis"));
        Assert.False(group.Success);
        Assert.False(motion.IsAxisHomed("PulseAxis"));
    }

    [Fact(Timeout = 5000)]
    public async Task Cancelled_connect_does_not_change_state()
    {
        var motion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var result = await motion.ConnectAsync(cancelled.Token);

        Assert.False(result.Success);
        Assert.Equal(MotionConnectionState.Disconnected, motion.ConnectionState);
    }

    [Fact(Timeout = 5000)]
    public async Task Waiting_move_reaches_the_position_and_a_queued_move_does_not()
    {
        var motion = await ConnectAsync();
        var queued = await motion.MoveAbsoluteAsync("AbsAxis", 30, "Move", waitForInPosition: false);
        var queuedStatus = motion.GetAxisStatus("AbsAxis");

        Assert.True(queued.Success, queued.Message);
        Assert.NotNull(queuedStatus);
        Assert.True(queuedStatus.Moving);
        Assert.Equal(0, queuedStatus.CommandPosition);
        Assert.True((await motion.StopAxisAsync("AbsAxis")).Success);

        var arrived = await motion.MoveRelativeAtVelocityAsync("AbsAxis", 4, 10, waitForInPosition: true);
        var arrivedStatus = motion.GetAxisStatus("AbsAxis");
        Assert.True(arrived.Success, arrived.Message);
        Assert.NotNull(arrivedStatus);
        Assert.False(arrivedStatus.Moving);
        Assert.Equal(4, arrivedStatus.CommandPosition);
        Assert.Equal(4, arrivedStatus.EncoderPosition);

        Assert.True((await motion.ClearAxisPosition("AbsAxis")).Success);
        Assert.Equal(0, motion.GetAxisStatus("AbsAxis")!.CommandPosition);
    }

    [Fact(Timeout = 5000)]
    public async Task Zero_or_missing_speed_is_rejected()
    {
        var motion = await ConnectAsync();
        var hold = await motion.MoveAbsoluteAsync("AbsAxis", 1, "Hold", true);
        var missing = await motion.MoveAbsoluteAsync("AbsAxis", 1, "NoSuchSpeed", true);

        Assert.False(hold.Success);
        Assert.Contains("MoveVel", hold.Message, StringComparison.Ordinal);
        Assert.False(missing.Success);
        Assert.Equal(0, motion.GetAxisStatus("AbsAxis")!.CommandPosition);
    }

    [Fact(Timeout = 5000)]
    public async Task Jog_sets_moving_and_stop_clears_it()
    {
        var motion = await ConnectAsync();
        Assert.True((await motion.JogAsync("EcAxis", JogDirection.Positive, 5)).Success);
        Assert.True(motion.GetAxisStatus("EcAxis")!.Moving);
        Assert.True((await motion.StopAxisAsync("EcAxis")).Success);
        Assert.False(motion.GetAxisStatus("EcAxis")!.Moving);
    }

    [Fact(Timeout = 5000)]
    public async Task Unconfirmed_stop_throws_and_status_read_failures_stop_the_axis()
    {
        var motion = await ConnectAsync();
        Assert.True((await motion.JogAsync("AbsAxis", JogDirection.Negative, 5)).Success);
        motion.UnconfirmedStopAxes.Add("AbsAxis");

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => motion.StopAxisAsync("AbsAxis"));

        Assert.Equal("AbsAxis", thrown.AxisName);
        Assert.True(motion.GetAxisStatus("AbsAxis")!.Moving);

        motion.UnconfirmedStopAxes.Clear();
        motion.StatusReadFailures = MotionLimits.StatusReadFailureLimit;
        var failed = await motion.StopAxisAsync("AbsAxis");
        Assert.False(failed.Success);
        Assert.False(motion.GetAxisStatus("AbsAxis")!.Moving);
    }

    [Fact(Timeout = 5000)]
    public async Task Stop_all_still_stops_later_axes_when_the_first_axis_cannot_confirm()
    {
        var motion = await ConnectAsync();
        Assert.True((await motion.JogAsync("AbsAxis", JogDirection.Positive, 5)).Success);
        Assert.True((await motion.JogAsync("EcAxis", JogDirection.Positive, 5)).Success);
        motion.UnconfirmedStopAxes.Add("AbsAxis");

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => motion.StopAllAxesAsync());

        Assert.Equal("AbsAxis", thrown.AxisName);
        Assert.True(motion.GetAxisStatus("AbsAxis")!.Moving);
        Assert.False(motion.GetAxisStatus("EcAxis")!.Moving);
        Assert.False(motion.GetAxisStatus("PulseAxis")!.Moving);
    }

    [Fact(Timeout = 5000)]
    public async Task Emergency_stop_clears_motion_without_returning_to_the_start()
    {
        var motion = await ConnectAsync();
        Assert.True((await motion.MoveAbsoluteAsync("AbsAxis", 8, "Move", true)).Success);
        Assert.True((await motion.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await motion.JogAsync("AbsAxis", JogDirection.Positive, 5)).Success);
        motion.UnconfirmedStopAxes.Add("AbsAxis");

        var stopped = await motion.EmergencyStopAllAsync();

        var status = motion.GetAxisStatus("AbsAxis");
        Assert.True(stopped.Success, stopped.Message);
        Assert.NotNull(status);
        Assert.False(status.Moving);
        Assert.Equal(8, status.CommandPosition);
        Assert.True(status.IsHomed);
    }

    [Fact(Timeout = 5000)]
    public async Task Enable_clears_the_axis_alarm()
    {
        var motion = await ConnectAsync();
        motion.SetAxisState("AbsAxis", alarm: true);
        var enabled = await motion.EnableAxisAsync("AbsAxis");
        var status = motion.GetAxisStatus("AbsAxis");

        Assert.True(enabled.Success, enabled.Message);
        Assert.NotNull(status);
        Assert.True(status.Enabled);
        Assert.False(status.Alarm);
    }

    [Fact(Timeout = 5000)]
    public async Task Set_zero_is_only_for_absolute_encoders_and_persist_keeps_the_first_backup()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-axis-");
        try
        {
            var axisFile = Path.Combine(root.FullName, "Axis.Json");
            File.WriteAllText(axisFile, "first");
            var motion = await ConnectAsync();
            motion.SetAxisState("AbsAxis", commandPosition: 5, encoderPosition: 6);

            var noDirectory = await motion.SetAxisZeroAsync("AbsAxis", persistAxisJson: true);
            Assert.False(noDirectory.Success);
            Assert.Equal(5, motion.GetAxisStatus("AbsAxis")!.CommandPosition);

            motion.HardwareDirectory = root.FullName;
            var pulse = await motion.SetAxisZeroAsync("PulseAxis", persistAxisJson: true);
            Assert.False(pulse.Success);
            Assert.Contains("绝对值", pulse.Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "Backup")));

            var zero = await motion.SetAxisZeroAsync("AbsAxis", persistAxisJson: true);
            Assert.True(zero.Success, zero.Message);
            Assert.Equal(0, motion.GetAxisStatus("AbsAxis")!.CommandPosition);
            Assert.Equal(0, motion.GetAxisStatus("AbsAxis")!.EncoderPosition);
            var original = Path.Combine(root.FullName, "Backup", "Axis.Json.original");
            Assert.Equal("first", File.ReadAllText(original));

            File.WriteAllText(axisFile, "second");
            Assert.True((await motion.SetAxisZeroAsync("AbsAxis", persistAxisJson: false)).Success);
            Assert.Equal("second", File.ReadAllText(axisFile));
            Assert.Equal("first", File.ReadAllText(original));

            for (var i = 0; i < 12; i++)
            {
                var persisted = await motion.SetAxisZeroAsync("AbsAxis", persistAxisJson: true);
                Assert.True(persisted.Success, persisted.Message);
            }

            var rolling = Directory.GetFiles(Path.Combine(root.FullName, "Backup"), "Axis.Json.*")
                .Select(Path.GetFileName)
                .Where(name => !string.Equals(name, "Axis.Json.original", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.Equal(10, rolling.Count);
            Assert.Equal("first", File.ReadAllText(original));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Safety_sample_is_scriptable_and_a_disconnected_read_does_not_throw()
    {
        var motion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection());
        var disconnected = motion.ReadSafetySample();
        Assert.True(disconnected.ReadFailed);

        await ConnectAsync(motion);
        motion.EmergencyStop = true;
        motion.SafetyStart = true;
        motion.DoorShield = true;
        var sample = motion.ReadSafetySample();

        Assert.False(sample.ReadFailed);
        Assert.True(sample.InputsComplete);
        Assert.True(sample.EmergencyStop);
        Assert.Equal("急停", sample.BlockingReason);
        Assert.True(sample.Start);
        Assert.True(sample.DoorShield);
        Assert.False(sample.DoorOpen);
        Assert.Null(motion.SafetyConfigWarning);

        motion.FailSafetyRead = true;
        Assert.True(motion.ReadSafetySample().ReadFailed);
        motion.SetInput("Stop", true);
        motion.FailSafetyRead = false;
        Assert.True(motion.ReadDi("Stop"));
    }

    [Fact(Timeout = 5000)]
    public async Task Incomplete_safety_inputs_warn_and_enabled_door_detection_requires_a_door_input()
    {
        var full = ConfigHardwareFixture.ReadProjection();
        var bare = new FakeMotionAdapter(full with { DigitalInputs = [] });
        await ConnectAsync(bare);
        Assert.Equal("安全输入缺失", bare.SafetyConfigWarning);
        Assert.False(bare.ReadSafetySample().InputsComplete);

        var doorRequired = new FakeMotionAdapter(full with
        {
            IsDoorEnable = true,
            DigitalInputs = full.DigitalInputs.Where(input => input.Func != DiFuncType.Door).ToList(),
        });
        await ConnectAsync(doorRequired);
        Assert.False(doorRequired.ReadSafetySample().InputsComplete);
        Assert.Null(doorRequired.ReadSafetySample().DoorOpen);
    }

    [Fact(Timeout = 5000)]
    public async Task Shield_output_can_be_written_and_cylinders_cycle()
    {
        var motion = await ConnectAsync();
        var written = await motion.WriteDoAsync(ShieldOutputs.SafetyDoorShielding, true);
        Assert.True(written.Success, written.Message);
        Assert.True(motion.ReadDo(ShieldOutputs.SafetyDoorShielding));

        var initial = motion.GetCylinderStatus("Clamp");
        Assert.NotNull(initial);
        Assert.True(initial.Retracted);
        Assert.False(initial.Extended);

        motion.FailCylinderMoves = true;
        Assert.False((await motion.CylinderActAsync("Clamp")).Success);
        Assert.True(motion.GetCylinderStatus("Clamp")!.Retracted);

        motion.FailCylinderMoves = false;
        Assert.True((await motion.CylinderActAsync("Clamp")).Success, "act");
        Assert.True(motion.GetCylinderStatus("Clamp")!.Retracted);
        Assert.False(motion.GetCylinderStatus("Clamp")!.Extended);
        Assert.True((await motion.CylindersOff()).Success);
        Assert.False(motion.ReadDo("ClampExtend"));
        Assert.False(motion.ReadDo("ClampRetract"));
    }

    [Fact(Timeout = 5000)]
    public async Task Driver_calls_are_serialized()
    {
        var motion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        motion.DriverEntered = entered;
        motion.DelayNextDriverCall = release;

        var connecting = motion.ConnectAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var disconnecting = motion.DisconnectAsync();

        Assert.Equal(MotionConnectionState.Disconnected, motion.ConnectionState);
        Assert.False(connecting.IsCompleted);
        Assert.False(disconnecting.IsCompleted);
        release.SetResult();

        Assert.True((await connecting.WaitAsync(TimeSpan.FromSeconds(2))).Success);
        Assert.True((await disconnecting.WaitAsync(TimeSpan.FromSeconds(2))).Success);
        Assert.Equal(MotionConnectionState.Disconnected, motion.ConnectionState);
        Assert.Equal(1, motion.MaxConcurrentDriverCalls);
    }

    [Fact(Timeout = 5000)]
    public async Task Search_limit_records_a_request_and_can_fail()
    {
        var motion = await ConnectAsync();
        var found = await motion.SearchLimitAsync("AbsAxis", safetyDistance: 2, maxTravel: 1000);
        Assert.True(found.Success, found.Message);
        Assert.True(motion.TryGetLastSearch("AbsAxis", out var safetyDistance, out var maxTravel));
        Assert.Equal(2, safetyDistance);
        Assert.Equal(1000, maxTravel);

        motion.FailSearch = true;
        Assert.False((await motion.SearchLimitAsync("AbsAxis", 2, 1000)).Success);
        Assert.False((await motion.SearchLimitAsync("AbsAxis", -1, 1000)).Success);
    }

    private static Task<FakeMotionAdapter> ConnectAsync() =>
        ConnectAsync(new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection()));

    private static async Task<FakeMotionAdapter> ConnectAsync(FakeMotionAdapter motion)
    {
        var connected = await motion.ConnectAsync();
        Assert.True(connected.Success, connected.Message);
        return motion;
    }
}
