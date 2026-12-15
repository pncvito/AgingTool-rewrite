using AgingTool.Modules.Alarm;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Events;
using Prism.Events;

namespace AgingTool.Tests.Unit;

public class AlarmServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Raise_same_code_keeps_one_alarm_and_refreshes_its_time()
    {
        var instant = Start;
        using var probe = new Probe(() => instant);

        probe.Service.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Warning, "轴报警");
        instant = instant.AddSeconds(1);
        probe.Service.Raise(AlarmCode.CylinderFault, AlarmSeverity.Error, "气缸故障");
        instant = instant.AddSeconds(1);
        probe.Service.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Critical, "轴报警已更新");

        Assert.Equal(3, probe.ChangedCount);
        Assert.Equal(3, probe.Published.Count);

        var active = probe.Service.Active;
        Assert.Equal(2, active.Count);
        Assert.Equal(AlarmCode.CylinderFault, active[0].Code);
        Assert.Equal(AlarmSeverity.Error, active[0].Severity);
        Assert.Equal("气缸故障", active[0].Message);
        Assert.Equal(Start.AddSeconds(1), active[0].RaisedAt);

        Assert.Equal(AlarmCode.AxisAlarm, active[1].Code);
        Assert.Equal(AlarmSeverity.Critical, active[1].Severity);
        Assert.Equal("轴报警已更新", active[1].Message);
        Assert.Equal(Start.AddSeconds(2), active[1].RaisedAt);

        Assert.True(probe.Service.IsActive(AlarmCode.AxisAlarm));
        Assert.True(probe.Service.IsActive(AlarmCode.CylinderFault));
        Assert.False(probe.Service.IsActive(AlarmCode.IoFault));
        Assert.Equal(AlarmSeverity.Critical, probe.Service.HighestSeverity);
        Assert.False(probe.Service.IsMuted);
        Assert.Equal(
            [AlarmCode.CylinderFault, AlarmCode.AxisAlarm],
            probe.Published[^1].Active.Select(alarm => alarm.Code));
    }

    [Fact]
    public void Mute_keeps_the_alarms_and_a_repeated_mute_does_not_notify()
    {
        var service = new AlarmService();
        var notifications = 0;
        service.Changed += () => notifications++;

        service.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停");
        service.Raise(AlarmCode.SafetyDoorOpen, AlarmSeverity.Error, "安全门");
        var beforeMute = service.Active;

        service.Mute();

        Assert.True(service.IsMuted);
        Assert.Same(beforeMute, service.Active);
        Assert.Equal(AlarmSeverity.Critical, service.HighestSeverity);
        Assert.Equal(3, notifications);

        service.Mute();
        Assert.Equal(3, notifications);

        service.Clear(AlarmCode.SafetyDoorOpen);
        Assert.True(service.IsMuted);
        Assert.False(service.IsActive(AlarmCode.SafetyDoorOpen));
        Assert.True(service.IsActive(AlarmCode.EmergencyStop));
        Assert.Equal(AlarmSeverity.Critical, service.HighestSeverity);

        service.ClearAll();
        Assert.True(service.IsMuted);
        Assert.Empty(service.Active);
        Assert.Null(service.HighestSeverity);

        service.ClearAll();
        service.Clear(AlarmCode.EmergencyStop);
        Assert.Equal(5, notifications);
    }

    [Fact]
    public void Raise_new_alarm_cancels_mute_and_same_code_does_not()
    {
        var instant = Start;
        using var probe = new Probe(() => instant);
        var service = probe.Service;

        service.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停");
        service.Mute();
        Assert.True(service.IsMuted);
        Assert.True(probe.Published[^1].IsMuted);

        instant = instant.AddSeconds(5);
        service.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停仍保持");

        Assert.True(service.IsMuted);
        var held = Assert.Single(service.Active);
        Assert.Equal("急停仍保持", held.Message);
        Assert.Equal(instant, held.RaisedAt);
        Assert.True(probe.Published[^1].IsMuted);
        Assert.Equal(AlarmSeverity.Critical, probe.Published[^1].HighestSeverity);

        service.Raise(AlarmCode.SafetyGratingBlocked, AlarmSeverity.Error, "光栅");

        Assert.False(service.IsMuted);
        Assert.False(probe.Published[^1].IsMuted);
        Assert.Equal(
            [AlarmCode.EmergencyStop, AlarmCode.SafetyGratingBlocked],
            service.Active.Select(alarm => alarm.Code));
        Assert.Equal(AlarmSeverity.Critical, service.HighestSeverity);

        service.Mute();
        service.Clear(AlarmCode.EmergencyStop);
        Assert.True(service.IsMuted);
        Assert.False(service.IsActive(AlarmCode.EmergencyStop));

        service.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停再次出现");

        Assert.False(service.IsMuted);
        Assert.False(probe.Published[^1].IsMuted);
        Assert.Equal(
            [AlarmCode.SafetyGratingBlocked, AlarmCode.EmergencyStop],
            service.Active.Select(alarm => alarm.Code));
        Assert.Equal("急停再次出现", service.Active[1].Message);
    }

    [Fact]
    public void Clear_removes_only_the_requested_code_and_a_later_raise_is_not_suppressed()
    {
        var service = new AlarmService();
        service.Raise(AlarmCode.SafetyInterlock, AlarmSeverity.Critical, "安全回路");
        service.Raise(AlarmCode.SafetyReadFailed, AlarmSeverity.Error, "安全输入");
        service.Mute();

        service.Clear(AlarmCode.IoFault);
        Assert.True(service.IsMuted);
        Assert.Equal(2, service.Active.Count);

        service.Clear(AlarmCode.SafetyInterlock);
        Assert.True(service.IsMuted);
        Assert.Equal(AlarmCode.SafetyReadFailed, Assert.Single(service.Active).Code);

        service.Clear(AlarmCode.SafetyReadFailed);
        Assert.False(service.IsActive(AlarmCode.SafetyReadFailed));
        service.Raise(AlarmCode.SafetyInterlock, AlarmSeverity.Critical, "安全回路再次出现");
        Assert.False(service.IsMuted);
        Assert.Equal("安全回路再次出现", Assert.Single(service.Active).Message);
    }

    [Fact]
    public void HighestSeverity_is_the_maximum_active_severity()
    {
        var service = new AlarmService();
        Assert.Null(service.HighestSeverity);

        service.Raise(AlarmCode.RecipeLoadFailed, AlarmSeverity.Warning, "配方");
        service.Raise(AlarmCode.PrecheckFailed, AlarmSeverity.Error, "预检");
        service.Raise(AlarmCode.CommunicationLost, AlarmSeverity.Critical, "掉线");
        Assert.Equal(AlarmSeverity.Critical, service.HighestSeverity);

        service.Clear(AlarmCode.CommunicationLost);
        Assert.Equal(AlarmSeverity.Error, service.HighestSeverity);

        service.Raise(AlarmCode.PrecheckFailed, AlarmSeverity.Warning, "预检降级");
        Assert.Equal(AlarmSeverity.Warning, service.HighestSeverity);
        Assert.Equal(
            [AlarmCode.RecipeLoadFailed, AlarmCode.PrecheckFailed],
            service.Active.Select(alarm => alarm.Code));
    }

    [Fact]
    public void Active_snapshot_stays_unchanged_when_a_later_alarm_is_raised()
    {
        var service = new AlarmService();
        var empty = service.Active;
        service.Raise(AlarmCode.IoFault, AlarmSeverity.Warning, "");
        Assert.Empty(empty);
        Assert.NotSame(empty, service.Active);
        Assert.Equal("", Assert.Single(service.Active).Message);

        var first = service.Active;
        service.Raise(AlarmCode.HistoryWriteFailed, AlarmSeverity.Error, "历史写入失败");
        Assert.Equal(AlarmCode.IoFault, Assert.Single(first).Code);
        Assert.Equal(2, service.Active.Count);
    }

    [Fact]
    public void Raise_rejects_a_null_message_and_an_undefined_code_without_changing_state()
    {
        var service = new AlarmService();
        service.Raise(AlarmCode.EmergencyStopCommandFailed, AlarmSeverity.Error, "急停指令失败");
        service.Mute();
        var active = service.Active;

        Assert.Throws<ArgumentNullException>(() =>
            service.Raise(AlarmCode.IoFault, AlarmSeverity.Warning, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.Raise((AlarmCode)1, AlarmSeverity.Error, "未知"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.Raise(AlarmCode.IoFault, (AlarmSeverity)9, "未知"));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.IsActive((AlarmCode)1));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Clear((AlarmCode)1));

        Assert.True(service.IsMuted);
        Assert.Same(active, service.Active);
    }

    [Fact]
    public void Concurrent_updates_keep_one_alarm_per_code_in_time_order()
    {
        var service = new AlarmService();
        var codes = Enum.GetValues<AlarmCode>();
        Parallel.For(0, 200, i =>
        {
            var code = codes[i % codes.Length];
            service.Raise(code, (AlarmSeverity)(i % 3), "m" + i);
            if ((i & 1) == 0)
            {
                service.Mute();
            }

            if (i % 4 == 0)
            {
                service.Clear(code);
            }

            _ = service.Active.Count;
            _ = service.HighestSeverity;
            _ = service.IsMuted;
            _ = service.IsActive(code);
        });

        var active = service.Active;
        Assert.Equal(active.Count, active.Select(alarm => alarm.Code).Distinct().Count());
        for (var i = 1; i < active.Count; i++)
        {
            Assert.True(active[i - 1].RaisedAt <= active[i].RaisedAt);
        }

        if (active.Count == 0)
        {
            Assert.Null(service.HighestSeverity);
        }
        else
        {
            Assert.Equal(active.Max(alarm => alarm.Severity), service.HighestSeverity);
        }
    }

    private sealed class Probe : IDisposable
    {
        private readonly SubscriptionToken _subscription;

        public Probe(Func<DateTimeOffset> clock)
        {
            var aggregator = new EventAggregator();
            Service = new AlarmService(aggregator, clock);
            Service.Changed += () => ChangedCount++;
            _subscription = aggregator.GetEvent<PubSubEvent<AlarmChangedEvent>>().Subscribe(
                OnPublished,
                ThreadOption.PublisherThread,
                keepSubscriberReferenceAlive: true);
        }

        public AlarmService Service { get; }

        public int ChangedCount { get; private set; }

        public List<AlarmChangedEvent> Published { get; } = [];

        public void Dispose() => _subscription.Dispose();

        private void OnPublished(AlarmChangedEvent payload)
        {
            Published.Add(payload);
            Assert.Same(Service.Active, payload.Active);
            Assert.Equal(Service.HighestSeverity, payload.HighestSeverity);
            Assert.Equal(Service.IsMuted, payload.IsMuted);
            Assert.Equal(ChangedCount, Published.Count);
        }
    }
}
