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

        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        Assert.True(adapter.IsAxisHomed("AbsAxis"));

        var resetSeen = new List<MotionConnectionState>();
        adapter.ConnectionStateChanged += resetSeen.Add;
        var reset = await adapter.ResetAsync();
        Assert.True(reset.Success, reset.Message);
        Assert.Contains(MotionConnectionState.Resetting, resetSeen);
        Assert.Equal(MotionConnectionState.Connected, adapter.ConnectionState);
        Assert.False(adapter.IsAxisHomed("AbsAxis"));
        Assert.Contains(driver.Calls, call => call.StartsWith("BoardReset", StringComparison.Ordinal));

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
    public async Task Three_home_kinds_use_distinct_driver_sequences()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        Assert.True((await adapter.HomeAxisAsync("AbsAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("SetPos:0:0", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("HomeMove:0", StringComparison.Ordinal));
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("BusHomeMove:0", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("EcAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("BusHomeProfile:1", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("BusHomeMove:1", StringComparison.Ordinal));

        Assert.True((await adapter.HomeAxisAsync("PulseAxis")).Success);
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMode:2", StringComparison.Ordinal));
        Assert.Contains(driver.Calls, call => call.StartsWith("HomeMove:2", StringComparison.Ordinal));

        driver.FailHome = true;
        driver.Calls.Clear();
        var failed = await adapter.HomeAxisAsync("PulseAxis");
        Assert.False(failed.Success);
        Assert.False(adapter.IsAxisHomed("PulseAxis"));
    }

    [Fact(Timeout = 5000)]
    public async Task Cylinder_completes_when_sensors_arrive_and_times_out_at_five_seconds()
    {
        var (adapter, driver, clock, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        // 低电平有效：0 为到位。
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
    public async Task Masked_output_write_leaves_the_other_bits_unchanged()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        driver.SetPhysicalOutput(2, high: true);
        driver.SetPhysicalOutput(3, high: false);
        var beforePort = driver.ReadOutPort(0, 0);

        var written = await adapter.WriteDoAsync("TriColorGreenLight", true);
        Assert.True(written.Success, written.Message);
        Assert.Contains(driver.Calls, call => call.StartsWith("Masked:", StringComparison.Ordinal));

        var afterPort = driver.ReadOutPort(0, 0);
        var greenBit = 1u << 2;
        Assert.Equal(beforePort & ~greenBit, afterPort & ~greenBit);
        Assert.Equal(true, adapter.ReadDo("TriColorGreenLight"));
        Assert.Equal(driver.PhysicalOutputHigh(3), ((beforePort >> 3) & 1u) == 1u);
    }

    [Fact(Timeout = 5000)]
    public async Task Connect_writes_shield_outputs_from_machine_setting()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        // 门/光栅检测关闭时，打开板卡写入屏蔽为开。低电平有效，逻辑开对应物理低。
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
        Assert.Equal(1, driver.MaxConcurrent);

        release.TrySetResult();
        Assert.True((await first).Success);
        Assert.True((await second).Success);
        Assert.Equal(1, adapter.MaxConcurrentDriverCalls);
        Assert.Equal(1, driver.MaxConcurrent);
    }

    [Fact(Timeout = 5000)]
    public async Task Stop_negation_and_low_active_inputs_produce_the_logical_value()
    {
        var (adapter, driver, _, _) = Create();
        Assert.True((await adapter.ConnectAsync()).Success);

        // Stop 配置了 ValueNegation。低电平有效且取反后，物理高电平才是逻辑 true。
        driver.SetPhysicalInput(3, high: true);
        Assert.Equal(true, adapter.ReadDi("Stop"));
        driver.SetPhysicalInput(3, high: false);
        Assert.Equal(false, adapter.ReadDi("Stop"));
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
