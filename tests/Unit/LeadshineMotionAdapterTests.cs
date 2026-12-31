using System.Diagnostics;
using AgingTool.Modules.Motion;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class LeadshineMotionAdapterTests
{
    [Fact(Timeout = 5000)]
    public async Task Connect_reset_and_three_heartbeat_failures_follow_spec()
    {
        var (adapter, driver, _, _) = Create();
        var seen = new List<MotionConnectionState>();
        adapter.ConnectionStateChanged += seen.Add;

        var connected = await adapter.ConnectAsync();
        Assert.True(connected.Success, connected.Message);
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
        Assert.Equal("McBAC632E", adapter.Config.Machine.ControllerType);
        Assert.Contains(driver.Calls, call => call.StartsWith("BoardInit:0:192.168.0.10", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("SetEquiv:0:1000", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("Enable:255", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("Version:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("SetOffset:0:", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        Assert.True(adapter.IsAxisHomed("AbsAxis"));

        var resetSeen = new List<MotionConnectionState>();
        adapter.ConnectionStateChanged += resetSeen.Add;
        var reset = await adapter.ResetAsync();
        Assert.True(reset.Success, reset.Message);
        Assert.Contains(MotionConnectionState.Resetting, resetSeen);
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
        Assert.False(adapter.IsAxisHomed("AbsAxis"));
        Assert.Contains(driver.Calls, call => call.StartsWith("SoftReset", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("ClearBus:0:2", StringComparison.Ordinal));
        Assert.True(driver.Calls.Count(call => call.StartsWith("BoardInit:", StringComparison.Ordinal)) >= 2);

        driver.LinkUp = false;
        adapter.PulseHeartbeat();
        adapter.PulseHeartbeat();
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
        adapter.PulseHeartbeat();
        Assert.Equal(MotionConnectionState.Failed, adapter.ConnectionState);
        Assert.False(adapter.IsAxisHomed("AbsAxis"));
        Assert.Contains("3", adapter.LastError, StringComparison.Ordinal);
        Assert.Contains(MotionConnectionState.Connecting, seen);
    }

    [Fact(Timeout = 5000)]
    public async Task Three_home_kinds_use_mapped_driver_sequences()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("Pmove:0:0:1", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("HomeMove:0", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("EcAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMode:1:0:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMove:1", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("PulseAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeResult:2", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMode:2:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMove:2", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeProfile:2:", StringComparison.Ordinal));

        driver.FailHome = true;
        var failed = await adapter.HomeAxisAsync("PulseAxis");
        Assert.False(failed.Success);
        Assert.False(adapter.IsAxisHomed("PulseAxis"));
    }

    [Fact(Timeout = 5000)]
    public async Task Cylinder_completes_when_sensors_arrive_and_times_out_at_five_seconds()
    {
        var (adapter, driver, clock, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetPhysicalInput(7, high: false);
        driver.SetPhysicalInput(8, high: true);
        var extended = await adapter.CylinderExtendAsync("Clamp", waitForSensor: true);
        Assert.True(extended.Success, extended.Message);
        var status = adapter.GetCylinderStatus("Clamp");
        Assert.NotNull(status);
        Assert.True(status.Extended);
        Assert.False(status.Retracted);

        driver.SetPhysicalInput(7, high: true);
        driver.SetPhysicalInput(8, high: true);
        var started = clock.GetUtcNow();
        var timedOut = await adapter.CylinderRetractAsync("Clamp", waitForSensor: true);
        Assert.False(timedOut.Success);
        Assert.Contains("超时", timedOut.Message, StringComparison.Ordinal);
        Assert.True(clock.GetUtcNow() - started >= TimeSpan.FromSeconds(MotionLimits.CylinderTimeoutSeconds));
        Assert.Contains("超时", adapter.GetCylinderError("Clamp"), StringComparison.Ordinal);
    }

    [Fact(Timeout = 5000)]
    public async Task Output_write_uses_single_bit_and_leaves_other_bits_unchanged()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetPhysicalOutput(2, high: true);
        driver.SetPhysicalOutput(3, high: false);

        var written = await adapter.WriteDoAsync("TriColorGreenLight", true);
        Assert.True(written.Success, written.Message);
        Assert.Contains(driver.Calls, call => call.StartsWith("WriteBit:2:", StringComparison.Ordinal));
        Assert.Equal(true, adapter.ReadDo("TriColorGreenLight"));
        Assert.False(driver.PhysicalOutputHigh(3));
    }

    [Fact(Timeout = 5000)]
    public async Task Connect_writes_shield_outputs_from_machine_setting()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        Assert.Equal(true, adapter.ReadDo(ShieldOutputs.SafetyDoorShielding));
        Assert.Equal(true, adapter.ReadDo(ShieldOutputs.GratingShielding));
        Assert.False(driver.PhysicalOutputHigh(0));
        Assert.False(driver.PhysicalOutputHigh(1));
    }

    [Fact(Timeout = 8000)]
    public async Task Driver_calls_are_serialized()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        driver.Entered = entered;
        driver.DelayNext = release;

        var first = Task.Run(() => adapter.EnableAxisAsync("AbsAxis"));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = Task.Run(() => adapter.EnableAxisAsync("EcAxis"));
        await WaitUntil(() => !second.IsCompleted && adapter.MaxConcurrentDriverCalls == 1);
        Assert.False(second.IsCompleted);
        Assert.Equal(1, adapter.MaxConcurrentDriverCalls);

        release.TrySetResult();
        Assert.True((await first).Success);
        Assert.True((await second).Success);
        Assert.Equal(1, adapter.MaxConcurrentDriverCalls);
    }

    [Fact(Timeout = 5000)]
    public async Task Waiting_does_not_block_estop_safety_or_connection_state()
    {
        var loaded = HardwareConfigReader.Load(ConfigHardwareFixture.Location);
        Assert.True(loaded.Success, loaded.Error);
        var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new LeadshineMotionAdapter(
            loaded.Config,
            driver,
            TimeProvider.System,
            async (_, token) => await hold.Task.WaitAsync(token).ConfigureAwait(false));
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetPhysicalInput(7, high: true);
        driver.SetPhysicalInput(8, high: true);
        using var cancel = new CancellationTokenSource();
        var waiting = adapter.CylinderExtendAsync("Clamp", waitForSensor: true, cancel.Token);
        await WaitUntil(() => !waiting.IsCompleted);

        var clock = Stopwatch.StartNew();
        var state = adapter.ConnectionState;
        var safety = adapter.ReadSafetySample();
        var estop = await adapter.EmergencyStopAllAsync();
        clock.Stop();

        Assert.Equal(MotionConnectionState.Connected, state);
        Assert.False(safety.ReadFailed);
        Assert.True(estop.Success, estop.Message);
        Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(200), clock.Elapsed.ToString());

        cancel.Cancel();
        hold.TrySetCanceled(cancel.Token);
        var finished = await waiting.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.False(finished.Success);
    }

    [Fact(Timeout = 5000)]
    public async Task Stop_negation_and_low_active_inputs_produce_the_logical_value()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetPhysicalInput(3, high: true);
        Assert.Equal(true, adapter.ReadDi("Stop"));
        driver.SetPhysicalInput(3, high: false);
        Assert.Equal(false, adapter.ReadDi("Stop"));
    }

    [Fact(Timeout = 5000)]
    public async Task Blocking_reason_includes_open_door_and_blocked_grating_when_enabled()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-door-");
        try
        {
            foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
            {
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)), overwrite: true);
            }

            File.WriteAllText(Path.Combine(directory.FullName, "MachineSetting.Json"), """
                { "MachineId": "1045-001", "MachineName": "1045-001", "IsDoorEnable": true, "IsGratingEnable": true }
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            driver.SetPhysicalInput(1, high: false);

            driver.SetPhysicalInput(5, high: true);
            var door = adapter.ReadSafetySample();
            Assert.Equal(true, door.DoorOpen);
            Assert.Contains(door.OpenDoors, name => name.Length > 0);
            Assert.Contains("安全门", door.BlockingReason, StringComparison.Ordinal);

            driver.SetPhysicalInput(5, high: false);
            driver.SetPhysicalInput(6, high: false);
            var grating = adapter.ReadSafetySample();
            Assert.Equal(true, grating.GratingBlocked);
            Assert.Contains("光栅", grating.BlockingReason, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Failed_safety_read_sets_read_failed_instead_of_false()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.FailDiRead = true;

        var sample = adapter.ReadSafetySample();
        Assert.True(sample.ReadFailed);
    }

    [Fact(Timeout = 5000)]
    public async Task Axis_io_bits_match_leadshine_masks()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.SetAxisIo(0, 0x01 | 0x02 | 0x04 | 0x10);

        var status = adapter.GetAxisStatus("AbsAxis");
        Assert.NotNull(status);
        Assert.True(status.Alarm);
        Assert.True(status.PositiveLimit);
        Assert.True(status.NegativeLimit);
        Assert.True(status.Origin);
    }

    [Fact(Timeout = 5000)]
    public async Task Missing_machine_setting_does_not_enable_shield_outputs()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-shield-");
        try
        {
            foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
            {
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)), overwrite: true);
            }

            File.Delete(Path.Combine(directory.FullName, "MachineSetting.Json"));
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            Assert.Equal(false, adapter.ReadDo(ShieldOutputs.SafetyDoorShielding));
            Assert.Equal(false, adapter.ReadDo(ShieldOutputs.GratingShielding));
            Assert.True(driver.PhysicalOutputHigh(0));
            Assert.True(driver.PhysicalOutputHigh(1));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Version_probe_failure_disables_heartbeat_without_failing_connect()
    {
        var (adapter, driver, _, _) = Create();
        driver.FailVersionProbe = true;
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
        driver.LinkUp = false;
        adapter.PulseHeartbeat();
        adapter.PulseHeartbeat();
        adapter.PulseHeartbeat();
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
    }

    [Fact(Timeout = 5000)]
    public async Task Reset_reconnects_after_the_handle_drops()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.DropHandleOnReset = true;
        var reset = await adapter.ResetAsync();
        Assert.True(reset.Success, reset.Message);
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
        Assert.Contains(driver.Calls, call => call.StartsWith("GetBus:", StringComparison.Ordinal));
        Assert.True(driver.Calls.Count(call => call.StartsWith("BoardClose", StringComparison.Ordinal)) >= 1);
    }

    [Fact(Timeout = 5000)]
    public async Task Home_wait_uses_home_result_and_fails_on_alarm()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.SetAxisIo(2, 0x01);
        var failed = await adapter.HomeAxisAsync("PulseAxis");
        Assert.False(failed.Success);
        Assert.Contains("报警", failed.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 5000)]
    public async Task Stopping_one_axis_does_not_abort_another_axis_home()
    {
        var loaded = HardwareConfigReader.Load(ConfigHardwareFixture.Location);
        Assert.True(loaded.Success, loaded.Error);
        var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new LeadshineMotionAdapter(
            loaded.Config,
            driver,
            TimeProvider.System,
            async (_, token) =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(token).ConfigureAwait(false);
            });
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.HoldHome = true;
        var home = adapter.HomeAxisAsync("PulseAxis");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var stopped = adapter.StopAxisAsync("EcAxis");
        driver.CompleteHome(2);
        release.TrySetResult();
        Assert.True((await home.WaitAsync(TimeSpan.FromSeconds(2))).Success);
        await stopped.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact(Timeout = 5000)]
    public async Task Stopping_an_alarmed_axis_succeeds_and_stop_all_continues()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetAxisIo(0, 0x01);
        var stopped = await adapter.StopAxisAsync("AbsAxis");
        Assert.True(stopped.Success, stopped.Message);

        driver.SetAxisIo(0, 0x01);
        driver.SetAxisIo(1, 0x01);
        driver.Calls.Clear();
        var stoppedAll = await adapter.StopAllAxesAsync();
        Assert.True(stoppedAll.Success, stoppedAll.Message);
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:0:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:1:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:2:", StringComparison.Ordinal));
    }

    [Fact(Timeout = 5000)]
    public async Task Stop_all_issues_stop_to_every_axis_when_one_axis_rejects_stop()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.JogAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        Assert.True((await adapter.JogAsync("EcAxis", JogDirection.Positive, 10)).Success);
        driver.FailStopAxes.Add(0);
        driver.Calls.Clear();

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => adapter.StopAllAxesAsync());
        Assert.Equal("AbsAxis", thrown.AxisName);
        Assert.Contains("拒绝", thrown.Message, StringComparison.Ordinal);
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:0:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:1:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:2:", StringComparison.Ordinal));
    }

    [Fact(Timeout = 8000)]
    public async Task Stop_all_reports_unsettled_when_stop_was_accepted()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.JogAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        driver.UnsettledStopAxes.Add(0);

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => adapter.StopAllAxesAsync());
        Assert.Equal("AbsAxis", thrown.AxisName);
        Assert.Contains("无法确认停稳", thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("拒绝", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 5000)]
    public async Task Rejected_stop_all_does_not_wait_for_other_axes_to_settle()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.JogAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        Assert.True((await adapter.JogAsync("EcAxis", JogDirection.Positive, 10)).Success);
        driver.FailStopAxes.Add(0);
        driver.UnsettledStopAxes.Add(1);

        var started = Stopwatch.StartNew();
        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => adapter.StopAllAxesAsync());
        Assert.Equal("AbsAxis", thrown.AxisName);
        Assert.Contains("拒绝", thrown.Message, StringComparison.Ordinal);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(2));
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:1:", StringComparison.Ordinal));
    }

    [Fact(Timeout = 8000)]
    public async Task Stop_all_unsettled_axes_share_one_settle_deadline()
    {
        var (adapter, driver, clock, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.JogAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        Assert.True((await adapter.JogAsync("EcAxis", JogDirection.Positive, 10)).Success);
        driver.UnsettledStopAxes.Add(0);
        driver.UnsettledStopAxes.Add(1);
        var started = clock.GetUtcNow();

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => adapter.StopAllAxesAsync());

        Assert.Contains("无法确认停稳", thrown.Message, StringComparison.Ordinal);
        Assert.True(clock.GetUtcNow() - started < TimeSpan.FromSeconds(8));
        Assert.True(clock.GetUtcNow() - started >= TimeSpan.FromSeconds(5));
    }

    [Fact(Timeout = 5000)]
    public async Task Cancelled_move_does_not_treat_settle_cancellation_as_unconfirmed()
    {
        var loaded = HardwareConfigReader.Load(ConfigHardwareFixture.Location);
        Assert.True(loaded.Success, loaded.Error);
        var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
        var clock = new ManualClock();
        var adapter = new LeadshineMotionAdapter(
            loaded.Config,
            driver,
            clock,
            (delay, token) =>
            {
                clock.Advance(delay);
                return Task.Delay(1, token);
            });
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        driver.HoldMoves = true;
        using var cts = new CancellationTokenSource();
        var move = adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 5, 10, waitForInPosition: true, cts.Token);
        await WaitUntil(() => driver.Calls.Any(call => call.StartsWith("Pmove:0:", StringComparison.Ordinal)));
        cts.Cancel();

        var result = await move;
        Assert.False(result.Success);
        Assert.Contains("取消", result.Message, StringComparison.Ordinal);
        Assert.False(adapter.GetAxisStatus("AbsAxis")!.Moving);
    }

    [Fact(Timeout = 5000)]
    public async Task Stop_all_check_done_exception_is_an_unconfirmed_stop()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.JogAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        driver.ThrowOnCheckDone = true;

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => adapter.StopAllAxesAsync());
        Assert.Contains("未确认停稳", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 8000)]
    public async Task Cancelled_stop_all_still_confirms_or_reports_unsettled()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.JogAsync("AbsAxis", JogDirection.Positive, 10)).Success);
        driver.UnsettledStopAxes.Add(0);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var thrown = await Assert.ThrowsAsync<AxisStopUnconfirmedException>(
            () => adapter.StopAllAxesAsync(cts.Token));
        Assert.Contains("无法确认停稳", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 5000)]
    public async Task Home_offset_honors_a_stop_requested_since_homing_started()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-home-offset-stop-");
        try
        {
            WriteMotionFixture(directory.FullName, motorType: 2, homeOffset: 1.25, maxVel: 20);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind) { HoldHome = true };
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                async (_, token) =>
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token).ConfigureAwait(false);
                    clock.Advance(TimeSpan.FromMilliseconds(20));
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            var home = adapter.HomeAxisAsync("EcAxis");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var stop = adapter.StopAxisAsync("EcAxis");
            driver.CompleteHome(1);
            release.TrySetResult();
            var result = await home.WaitAsync(TimeSpan.FromSeconds(2));
            await stop.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.False(result.Success);
            Assert.DoesNotContain(driver.Calls, call => call.StartsWith("Pmove:1:", StringComparison.Ordinal));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Cancelled_move_throws_when_the_stop_cannot_be_confirmed()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        driver.HoldMoves = true;
        driver.FailStopAxes.Add(0);
        using var cts = new CancellationTokenSource();
        var move = adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 5, 10, waitForInPosition: true, cts.Token);
        await WaitUntil(() => driver.Calls.Any(call => call.StartsWith("Pmove:0:", StringComparison.Ordinal)));
        cts.Cancel();

        await Assert.ThrowsAsync<AxisStopUnconfirmedException>(() => move);
    }

    [Fact(Timeout = 5000)]
    public async Task Stop_before_pmove_does_not_issue_the_move()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        driver.Calls.Clear();
        driver.Entered = entered;
        driver.DelayNext = release;
        var move = Task.Run(() => adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 4, 10, waitForInPosition: false));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var stopBefore = adapter.AxisStopRequests("AbsAxis");
        var stop = Task.Run(() => adapter.StopAxisAsync("AbsAxis"));
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (adapter.AxisStopRequests("AbsAxis") == stopBefore && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5);
        }

        Assert.True(adapter.AxisStopRequests("AbsAxis") > stopBefore);
        release.TrySetResult();
        var moved = await move.WaitAsync(TimeSpan.FromSeconds(2));
        await stop.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(moved.Success);
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("Pmove:0:", StringComparison.Ordinal));
    }

    [Fact(Timeout = 5000)]
    public async Task Mid_move_alarm_uses_an_immediate_stop()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        driver.HoldMoves = true;
        driver.SetAxisIo(0, 0x01);
        driver.Calls.Clear();
        var result = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 5, 10, waitForInPosition: true);

        Assert.False(result.Success);
        Assert.Contains("Stop:0:1", driver.Calls);
    }

    [Theory(Timeout = 5000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Zero_deceleration_ignores_dec_stop_time_result_on_both_card_types(bool dmc)
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-dec0-");
        try
        {
            foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
            {
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)), overwrite: true);
            }

            if (dmc)
            {
                File.WriteAllText(Path.Combine(directory.FullName, "MC.json"), """
                    { "$type": "McEMC5000E", "AutoOpen": true, "CardNo": 0, "Equiv": 1000 }
                    """);
                File.WriteAllText(Path.Combine(directory.FullName, "脉冲当量配置.ini"), """
                    [Equiv]
                    0=1000
                    """);
            }

            File.WriteAllText(Path.Combine(directory.FullName, "Speed.json"), """
                {
                  "Speeds": [
                    { "Name": "Move", "MoveVel": 50, "MaxVel": 100, "Dec": 0 }
                  ]
                }
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            Assert.Equal(dmc ? LeadshineCardKind.Dmc : LeadshineCardKind.Smc, loaded.Config!.CardKind);
            var driver = new FakeLeadshineDriver(loaded.Config.CardKind) { DecStopResult = 7 };
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);

            var moved = await adapter.MoveAbsoluteAsync("AbsAxis", 1, "Move", waitForInPosition: true);
            Assert.True(moved.Success, moved.Message);
            Assert.Contains(driver.Calls, call => call.StartsWith("DecStop:0:0", StringComparison.Ordinal));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Absolute_encoder_connect_uses_home_offset_not_home_coordinate()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-abs-homeoffset-");
        try
        {
            foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
            {
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)), overwrite: true);
            }

            File.WriteAllText(Path.Combine(directory.FullName, "Axis.Json"), """
                {
                  "Axes": [
                    {
                      "Name": "AbsAxis",
                      "Channel": 0,
                      "HomeKind": "AbsoluteEncoder",
                      "HomeOrder": 1,
                      "IsAbsEncoder": true,
                      "HomeProperty": { "HomeOffset": 1.25, "HomeCoordinate": 9 }
                    },
                    { "Name": "EcAxis", "Channel": 1, "HomeKind": "EtherCatServo", "HomeOrder": 2 },
                    { "Name": "PulseAxis", "Channel": 2, "HomeKind": "Pulse", "HomeOrder": 3 }
                  ]
                }
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            Assert.Contains(driver.Calls, call => call.StartsWith("SetOffset:0:1.25", StringComparison.Ordinal));
            Assert.DoesNotContain(driver.Calls, call => call.StartsWith("SetOffset:0:9", StringComparison.Ordinal));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Check_done_error_reports_axis_as_moving()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.SetDone(0, true);
        Assert.False(adapter.GetAxisStatus("AbsAxis")!.Moving);

        driver.CheckDoneResult = -3;
        var status = adapter.GetAxisStatus("AbsAxis");
        Assert.NotNull(status);
        Assert.True(status.Moving);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_that_ends_on_a_limit_or_alarm_is_not_success()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetAxisIo(0, 0x02);
        var limited = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 5, 10, waitForInPosition: true);
        Assert.False(limited.Success);
        Assert.Contains("限位", limited.Message, StringComparison.Ordinal);

        driver.SetAxisIo(0, 0);
        driver.SetAxisIo(1, 0x01);
        var alarmed = await adapter.MoveAbsoluteAtVelocityAsync("EcAxis", 5, 10, waitForInPosition: true);
        Assert.False(alarmed.Success);
        Assert.Contains("报警", alarmed.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_off_a_limit_succeeds_when_the_limit_releases()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        driver.SetAxisIo(0, 0x02);
        driver.AfterPmove = axis =>
        {
            if (axis == 0)
            {
                driver.SetAxisIo(0, 0);
            }
        };

        var moved = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 1, 10, waitForInPosition: true);
        Assert.True(moved.Success, moved.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task Encoder_axis_checks_gap_settling_and_target_tolerance()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-encoder-");
        try
        {
            WriteEncoderFixture(directory.FullName);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            Assert.Equal(0.05, loaded.Config!.Axes.Single(axis => axis.Name == "AbsAxis").TargetAndActPositionGap);
            var driver = new FakeLeadshineDriver(loaded.Config.CardKind);
            var clock = new ManualClock();
            var delays = new List<TimeSpan>();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    delays.Add(delay);
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);

            driver.SetEncoder(0, 1);
            var before = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 2, 10, waitForInPosition: true);
            Assert.False(before.Success);
            Assert.Contains("编码器", before.Message, StringComparison.Ordinal);

            driver.SetEncoder(0, 0);
            driver.AfterPmove = axis =>
            {
                if (axis == 0)
                {
                    driver.SetEncoder(0, driver.CommandOf(0) + 1);
                }
            };
            var after = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 2, 10, waitForInPosition: true);
            Assert.False(after.Success);
            Assert.Contains("编码器", after.Message, StringComparison.Ordinal);

            driver.SetCommand(0, 0);
            driver.SetEncoder(0, 0);
            driver.AfterPmove = axis =>
            {
                if (axis == 0)
                {
                    driver.SetCommand(0, 1.2);
                    driver.SetEncoder(0, 1.2);
                }
            };
            delays.Clear();
            var gap = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 2, 10, waitForInPosition: true);
            Assert.False(gap.Success);
            Assert.Contains("到位", gap.Message, StringComparison.Ordinal);
            Assert.Contains(TimeSpan.FromMilliseconds(20), delays);

            driver.AfterPmove = null;
            driver.SetCommand(0, 0);
            driver.SetEncoder(0, 0);
            var ok = await adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 2, 10, waitForInPosition: true);
            Assert.True(ok.Success, ok.Message);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Cancelled_move_stops_the_axis()
    {
        var loaded = HardwareConfigReader.Load(ConfigHardwareFixture.Location);
        Assert.True(loaded.Success, loaded.Error);
        var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holdWait = false;
        var adapter = new LeadshineMotionAdapter(
            loaded.Config,
            driver,
            TimeProvider.System,
            async (_, token) =>
            {
                if (!holdWait)
                {
                    return;
                }

                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
            });
        Assert.True((await adapter.ConnectAsync()).Success);
        holdWait = true;
        driver.HoldMoves = true;
        driver.HoldNextMove(0);
        using var cancel = new CancellationTokenSource();
        var moving = adapter.MoveAbsoluteAtVelocityAsync("AbsAxis", 8, 10, waitForInPosition: true, cancel.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancel.Cancel();
        var result = await moving.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(result.Success);
        Assert.Contains("取消", result.Message, StringComparison.Ordinal);
        Assert.Contains(driver.Calls, call => call.StartsWith("Stop:0:", StringComparison.Ordinal));
        Assert.True(driver.Calls.Count(call => call.StartsWith("CheckDone:0", StringComparison.Ordinal)) > 0);
    }

    [Fact(Timeout = 5000)]
    public async Task Home_and_limit_search_still_succeed_with_post_move_checks()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);
        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        Assert.True((await adapter.HomeAxisAsync("PulseAxis")).Success);

        driver.AfterPmove = axis =>
        {
            if (axis == 0)
            {
                driver.SetAxisIo(0, 0);
            }
        };
        driver.SetAxisIo(0, 0x02);
        var sought = await adapter.SearchLimitAsync("AbsAxis", safetyDistance: 1, maxTravel: 20);
        Assert.True(sought.Success, sought.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task Set_axis_zero_prunes_backups_to_original_plus_ten()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-backup-");
        try
        {
            foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
            {
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)), overwrite: true);
            }

            File.WriteAllText(Path.Combine(directory.FullName, "Axis.Json"), """
                {
                  "Axes": [
                    { "Name": "AbsAxis", "Channel": 0, "HomeKind": "AbsoluteEncoder", "HomeOrder": 1, "SlaveId": 4, "Address": 24831, "SubIndex": 0 },
                    { "Name": "EcAxis", "Channel": 1, "HomeKind": "EtherCatServo", "HomeOrder": 2 },
                    { "Name": "PulseAxis", "Channel": 2, "HomeKind": "Pulse", "HomeOrder": 3 }
                  ]
                }
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind) { NodeOdValue = 11 };
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);

            for (var i = 0; i < 12; i++)
            {
                var zero = await adapter.SetAxisZeroAsync("AbsAxis", persistAxisJson: true);
                Assert.True(zero.Success, zero.Message);
            }

            var backup = Path.Combine(directory.FullName, "Backup");
            var files = Directory.GetFiles(backup).Select(Path.GetFileName).ToArray();
            Assert.Contains("Axis.Json.original", files);
            Assert.Equal(11, files.Length);
            Assert.Equal(10, files.Count(name => !string.Equals(name, "Axis.Json.original", StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Set_axis_zero_reads_node_od_and_clears_home()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-zero-");
        try
        {
            foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
            {
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)), overwrite: true);
            }

            File.WriteAllText(Path.Combine(directory.FullName, "Axis.Json"), """
                {
                  "Axes": [
                    { "Name": "AbsAxis", "Channel": 0, "HomeKind": "AbsoluteEncoder", "HomeOrder": 1, "SlaveId": 4, "Address": 24831, "SubIndex": 0 },
                    { "Name": "EcAxis", "Channel": 1, "HomeKind": "EtherCatServo", "HomeOrder": 2 },
                    { "Name": "PulseAxis", "Channel": 2, "HomeKind": "Pulse", "HomeOrder": 3 }
                  ]
                }
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind) { NodeOdValue = 88 };
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
            var zero = await adapter.SetAxisZeroAsync("AbsAxis", persistAxisJson: true);
            Assert.True(zero.Success, zero.Message);
            Assert.False(adapter.IsAxisHomed("AbsAxis"));
            Assert.Contains(driver.Calls, call => call.StartsWith("NodeOd:2:4:24831:0:32", StringComparison.Ordinal));
            Assert.Contains(driver.Calls, call => call.StartsWith("SetOffset:0:88", StringComparison.Ordinal));
            Assert.Contains("88", File.ReadAllText(Path.Combine(directory.FullName, "Axis.Json")), StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Ethercat_non_leadshine_home_applies_offset_after_home()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-offset-");
        try
        {
            WriteMotionFixture(directory.FullName, motorType: 2, homeOffset: 3.5, maxVel: 40);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            Assert.True((await adapter.HomeAxisAsync("EcAxis")).Success);
            Assert.Contains(driver.Calls, call => call.StartsWith("HomePos:1:2:0", StringComparison.Ordinal));
            Assert.Contains(driver.Calls, call => call.Contains("Pmove:1:3.5:1", StringComparison.Ordinal) || call.StartsWith("Pmove:1:", StringComparison.Ordinal));
            Assert.Contains(driver.Calls, call => call.StartsWith("SetPos:1:2.5", StringComparison.Ordinal));
            Assert.Contains(driver.Calls, call => call.StartsWith("ClearAxis:1", StringComparison.Ordinal));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task Kaifull_ex_home_profile_is_converted_after_maxvel_clamp()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-kaifull-");
        try
        {
            WriteMotionFixture(directory.FullName, motorType: 9, homeOffset: 0, maxVel: 10, homeMode: 1);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
            var clock = new ManualClock();
            var adapter = new LeadshineMotionAdapter(
                loaded.Config,
                driver,
                clock,
                (delay, _) =>
                {
                    clock.Advance(delay);
                    return Task.CompletedTask;
                });
            Assert.True((await adapter.ConnectAsync()).Success);
            Assert.True((await adapter.HomeAxisAsync("EcAxis")).Success);
            var equiv = 1000.0;
            var k = Math.Round(10000.0 / equiv, 4);
            var converted = Math.Round(10 / equiv / 0.01 / k, 4);
            Assert.Contains(driver.Calls, call => call.StartsWith($"HomeProfile:1:", StringComparison.Ordinal) && call.Contains($":{converted}:", StringComparison.Ordinal));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void WriteMotionFixture(string directory, int motorType, double homeOffset, double maxVel, int homeMode = 3)
    {
        foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
        {
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)), overwrite: true);
        }

        File.WriteAllText(Path.Combine(directory, "Axis.Json"), $$"""
            {
              "Axes": [
                { "Name": "AbsAxis", "Channel": 0, "HomeKind": "AbsoluteEncoder", "HomeOrder": 1 },
                {
                  "Name": "EcAxis",
                  "Channel": 1,
                  "HomeKind": "EtherCatServo",
                  "HomeOrder": 2,
                  "MotorType": {{motorType}},
                  "MaxVel": {{maxVel}},
                  "HomeProperty": { "Mode": {{homeMode}}, "MoveDir": 1, "HomeOffset": {{homeOffset}}, "HomeCoordinate": 2.5, "SpeedName": "Move", "HomeOrder": 2 }
                },
                { "Name": "PulseAxis", "Channel": 2, "HomeKind": "Pulse", "HomeOrder": 3 }
              ]
            }
            """);
    }

    private static void WriteEncoderFixture(string directory)
    {
        foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
        {
            File.Copy(file, Path.Combine(directory, Path.GetFileName(file)), overwrite: true);
        }

        File.WriteAllText(Path.Combine(directory, "Axis.Json"), """
            {
              "Axes": [
                {
                  "Name": "AbsAxis",
                  "Channel": 0,
                  "HomeKind": "AbsoluteEncoder",
                  "HomeOrder": 1,
                  "IsHasEncoder": true,
                  "EncoderAndPositionGap": 0.1,
                  "TargetAndActPositionGap": 0.05,
                  "EncoderAndPositionStableDelayMs": 20
                },
                { "Name": "EcAxis", "Channel": 1, "HomeKind": "EtherCatServo", "HomeOrder": 2 },
                { "Name": "PulseAxis", "Channel": 2, "HomeKind": "Pulse", "HomeOrder": 3 }
              ]
            }
            """);
    }

    private static (LeadshineMotionAdapter Adapter, FakeLeadshineDriver Driver, ManualClock Clock, HardwareConfig Config) Create()
    {
        var loaded = HardwareConfigReader.Load(ConfigHardwareFixture.Location);
        Assert.True(loaded.Success, loaded.Error);
        var driver = new FakeLeadshineDriver(loaded.Config!.CardKind);
        var clock = new ManualClock();
        var adapter = new LeadshineMotionAdapter(
            loaded.Config,
            driver,
            clock,
            (delay, _) =>
            {
                clock.Advance(delay);
                return Task.CompletedTask;
            });
        return (adapter, driver, clock, loaded.Config);
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 2000)
    {
        var start = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - start > timeoutMs)
            {
                throw new TimeoutException("等待条件超时。");
            }

            await Task.Delay(5);
        }
    }
}
