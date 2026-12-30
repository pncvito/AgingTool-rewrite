using AgingTool.Modules.Aging;
using AgingTool.Modules.Alarm;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class TowerLightServiceTests
{
    [Fact]
    public async Task Running_without_critical_alarm_turns_green_on()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: true, yellow: false, red: false, buzzer: false);
    }

    [Fact]
    public async Task Idle_without_alarm_turns_yellow_on()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: false, yellow: true, red: false, buzzer: false);
    }

    [Fact]
    public async Task Critical_alarm_turns_red_and_buzzer_on_even_while_running()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停");

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: false, yellow: false, red: true, buzzer: true);
    }

    [Fact]
    public async Task Warning_alarm_does_not_count_as_critical_for_the_tower()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Warning, "轴警告");
        Assert.True(world.Alarms.IsActive(AlarmCode.AxisAlarm));

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: true, yellow: false, red: false, buzzer: false);
    }

    [Fact]
    public async Task Error_alarm_while_running_keeps_green_because_it_is_not_critical()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Alarms.Raise(AlarmCode.SafetyDoorOpen, AlarmSeverity.Error, "安全门");
        Assert.True(world.Alarms.IsActive(AlarmCode.SafetyDoorOpen));
        Assert.Equal(AlarmSeverity.Error, world.Alarms.HighestSeverity);

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: true, yellow: false, red: false, buzzer: false);
    }

    [Fact]
    public async Task Faulted_with_uncleared_error_turns_red_and_buzzer_on()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Faulted;
        world.Alarms.Raise(AlarmCode.SafetyDoorOpen, AlarmSeverity.Error, "安全门");

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: false, yellow: false, red: true, buzzer: true);
    }

    [Fact]
    public async Task Faulted_with_only_a_warning_stays_yellow()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Faulted;
        world.Alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Warning, "轴警告");

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: false, yellow: true, red: false, buzzer: false);
    }

    [Fact]
    public async Task Mute_stops_the_buzzer_and_keeps_the_red_light()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Idle;
        world.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停");
        world.Alarms.Mute();

        await world.Tower.RefreshAsync();

        AssertOutputs(world.Motion, green: false, yellow: false, red: true, buzzer: false);
    }

    [Fact]
    public async Task Unchanged_state_is_rewritten_after_five_seconds()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        await world.Tower.RefreshAsync();
        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));

        Assert.True((await world.Motion.WriteDoAsync(TowerLightOutputs.TriColorGreenLight, false)).Success);
        world.Clock.Advance(TimeSpan.FromSeconds(4));
        await world.Tower.RefreshAsync();
        Assert.Equal(false, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));

        world.Clock.Advance(TimeSpan.FromSeconds(1));
        await world.Tower.RefreshAsync();
        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
    }

    [Fact]
    public async Task Turn_off_clears_every_tower_output()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停");
        await world.Tower.RefreshAsync();
        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorRedLight));

        await world.Tower.TurnOffAsync();

        AssertOutputs(world.Motion, green: false, yellow: false, red: false, buzzer: false);
    }

    [Fact]
    public async Task Failed_do_write_retries_on_the_next_refresh()
    {
        await using var world = await TowerWorld.CreateAsync();
        world.Engine.State = AgingEngineState.Running;
        world.Motion.FailDoWrites.Add(TowerLightOutputs.TriColorGreenLight);

        await world.Tower.RefreshAsync();
        Assert.NotEqual(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));

        world.Motion.FailDoWrites.Clear();
        await world.Tower.RefreshAsync();
        Assert.Equal(true, world.Motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
    }

    [Fact]
    public async Task Missing_tower_outputs_are_skipped()
    {
        var motion = new FakeMotionAdapter(new MotionConfigProjection
        {
            DigitalOutputs = [new DoInfo { Name = "ClampExtend", Channel = 0 }],
        });
        Assert.True((await motion.ConnectAsync()).Success);
        var engine = new FakeAgingEngine { State = AgingEngineState.Running };
        var tower = new TowerLightService(motion, new AlarmService(), engine, new SafetyMonitorTests.MutableClock(), null);

        await tower.RefreshAsync();
        await tower.TurnOffAsync();

        Assert.Null(motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
    }

    private static void AssertOutputs(
        FakeMotionAdapter motion,
        bool green,
        bool yellow,
        bool red,
        bool buzzer)
    {
        Assert.Equal(green, motion.ReadDo(TowerLightOutputs.TriColorGreenLight));
        Assert.Equal(yellow, motion.ReadDo(TowerLightOutputs.TriColorYellowLight));
        Assert.Equal(red, motion.ReadDo(TowerLightOutputs.TriColorRedLight));
        Assert.Equal(buzzer, motion.ReadDo(TowerLightOutputs.Buzzer));
    }

    private sealed class TowerWorld : IAsyncDisposable
    {
        private TowerWorld(
            FakeMotionAdapter motion,
            FakeAgingEngine engine,
            AlarmService alarms,
            TowerLightService tower,
            SafetyMonitorTests.MutableClock clock)
        {
            Motion = motion;
            Engine = engine;
            Alarms = alarms;
            Tower = tower;
            Clock = clock;
        }

        public FakeMotionAdapter Motion { get; }

        public FakeAgingEngine Engine { get; }

        public AlarmService Alarms { get; }

        public TowerLightService Tower { get; }

        public SafetyMonitorTests.MutableClock Clock { get; }

        public static async Task<TowerWorld> CreateAsync()
        {
            var motion = new FakeMotionAdapter(new MotionConfigProjection
            {
                DigitalOutputs =
                [
                    new DoInfo { Name = TowerLightOutputs.TriColorGreenLight, Channel = 0 },
                    new DoInfo { Name = TowerLightOutputs.TriColorYellowLight, Channel = 1 },
                    new DoInfo { Name = TowerLightOutputs.TriColorRedLight, Channel = 2 },
                    new DoInfo { Name = TowerLightOutputs.Buzzer, Channel = 3 },
                ],
            });
            Assert.True((await motion.ConnectAsync()).Success);
            var engine = new FakeAgingEngine();
            var alarms = new AlarmService();
            var clock = new SafetyMonitorTests.MutableClock();
            var tower = new TowerLightService(motion, alarms, engine, clock, null);
            return new TowerWorld(motion, engine, alarms, tower, clock);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
