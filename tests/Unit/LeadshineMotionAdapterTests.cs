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
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("HomeMove:0", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("SetPos:0:0", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("EcAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMode:1:0:", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMove:1", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("PulseAxis")).Success);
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
        await Task.Delay(50);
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
        var waiting = adapter.CylinderExtendAsync("Clamp", waitForSensor: true);
        await Task.Delay(30);

        var clock = Stopwatch.StartNew();
        var state = adapter.ConnectionState;
        var safety = adapter.ReadSafetySample();
        var estop = await adapter.EmergencyStopAllAsync();
        clock.Stop();

        Assert.Equal(MotionConnectionState.Connected, state);
        Assert.False(safety.ReadFailed);
        Assert.True(estop.Success, estop.Message);
        Assert.True(clock.Elapsed < TimeSpan.FromMilliseconds(200), clock.Elapsed.ToString());

        hold.TrySetResult();
        await waiting;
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
}
