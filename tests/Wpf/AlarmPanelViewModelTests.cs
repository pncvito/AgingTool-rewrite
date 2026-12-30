using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Modules.Alarm;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Events;

namespace AgingTool.Tests.Wpf;

public class AlarmPanelViewModelTests
{
    [Fact]
    public void Empty_state_has_no_rows_and_disables_mute_and_clear()
    {
        using var harness = Harness.Create();

        Assert.Empty(harness.ViewModel.Alarms);
        Assert.Equal(0, harness.ViewModel.ActiveCount);
        Assert.Equal("0", harness.ViewModel.BadgeText);
        Assert.True(harness.ViewModel.IsEmpty);
        Assert.False(harness.ViewModel.HasAlarms);
        Assert.Equal(AlarmPanelViewModel.EmptyStateText, harness.ViewModel.EmptyText);
        Assert.Equal(AlarmPanelViewModel.EmptyStateText, harness.ViewModel.StatusText);
        Assert.False(harness.ViewModel.IsMuted);
        Assert.False(harness.ViewModel.MuteCommand.CanExecute());
        Assert.False(harness.ViewModel.ClearAllCommand.CanExecute());
    }

    [Fact]
    public void Raise_updates_the_list_badge_and_enables_actions()
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");

        var row = Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal(AlarmCode.EmergencyStop, row.Code);
        Assert.Equal("2001", row.CodeText);
        Assert.Equal("急停按下", row.Message);
        Assert.Equal("严重", row.SeverityText);
        Assert.True(row.IsCritical);
        Assert.True(row.IsSevere);
        Assert.Equal(1, harness.ViewModel.ActiveCount);
        Assert.Equal("1", harness.ViewModel.BadgeText);
        Assert.Equal("严重", harness.ViewModel.HighestSeverityText);
        Assert.True(harness.ViewModel.HasAlarms);
        Assert.False(harness.ViewModel.IsEmpty);
        Assert.Contains("活动告警 1", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.True(harness.ViewModel.MuteCommand.CanExecute());
        Assert.True(harness.ViewModel.ClearAllCommand.CanExecute());
    }

    [Theory]
    [InlineData(AlarmSeverity.Warning, "警告", false, true)]
    [InlineData(AlarmSeverity.Error, "错误", true, false)]
    [InlineData(AlarmSeverity.Critical, "严重", true, false)]
    public void Severity_display_uses_chinese_labels(
        AlarmSeverity severity,
        string expected,
        bool severe,
        bool warning)
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.AxisAlarm, severity, "轴告警");

        var row = Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal(expected, row.SeverityText);
        Assert.Equal(severe, row.IsSevere);
        Assert.Equal(warning, row.IsWarning);
        Assert.Equal(expected, harness.ViewModel.HighestSeverityText);
        Assert.Equal(AlarmRowViewModel.FormatSeverity(severity), row.SeverityText);
    }

    [Fact]
    public void Timestamp_is_shown_in_local_time()
    {
        var raisedAt = new DateTimeOffset(2026, 12, 24, 3, 15, 42, TimeSpan.Zero);
        using var harness = Harness.Create(() => raisedAt);
        harness.Alarms.Raise(AlarmCode.SafetyDoorOpen, AlarmSeverity.Error, "安全门打开");

        var row = Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal(raisedAt, row.RaisedAt);
        Assert.Equal(AlarmRowViewModel.FormatLocalTime(raisedAt), row.TimeText);
        Assert.DoesNotContain("T", row.TimeText, StringComparison.Ordinal);
    }

    [Fact]
    public void Multiple_alarms_keep_service_order_and_highest_severity()
    {
        var clock = new SteppingClock(new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero));
        using var harness = Harness.Create(clock.Next);
        harness.Alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Warning, "轴警告");
        harness.Alarms.Raise(AlarmCode.CommunicationLost, AlarmSeverity.Critical, "通讯丢失");
        harness.Alarms.Raise(AlarmCode.CylinderFault, AlarmSeverity.Error, "气缸故障");

        Assert.Equal(3, harness.ViewModel.Alarms.Count);
        Assert.Equal("3", harness.ViewModel.BadgeText);
        Assert.Equal(AlarmCode.AxisAlarm, harness.ViewModel.Alarms[0].Code);
        Assert.Equal(AlarmCode.CommunicationLost, harness.ViewModel.Alarms[1].Code);
        Assert.Equal(AlarmCode.CylinderFault, harness.ViewModel.Alarms[2].Code);
        Assert.Equal("严重", harness.ViewModel.HighestSeverityText);
    }

    [Fact]
    public void Mute_stops_the_buzzer_flag_keeps_alarms_and_shows_toast()
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");

        Assert.True(harness.ViewModel.MuteCommand.CanExecute());
        harness.ViewModel.MuteCommand.Execute();

        Assert.Equal(1, harness.Alarms.MuteCalls);
        Assert.True(harness.Alarms.IsMuted);
        Assert.True(harness.ViewModel.IsMuted);
        Assert.Equal("已消音", harness.ViewModel.MuteStatusText);
        Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal(1, harness.ViewModel.ActiveCount);
        Assert.False(harness.ViewModel.MuteCommand.CanExecute());
        Assert.True(harness.ViewModel.ClearAllCommand.CanExecute());
        Assert.Contains(harness.Toasts.Shown, item =>
            item.Message == AlarmPanelViewModel.MuteToastMessage && item.Kind == ToastKind.Success);
        Assert.Contains("已消音", harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void New_alarm_after_mute_cancels_mute_and_reenables_the_command()
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        harness.ViewModel.MuteCommand.Execute();
        Assert.True(harness.ViewModel.IsMuted);

        harness.Alarms.Raise(AlarmCode.SafetyDoorOpen, AlarmSeverity.Error, "安全门打开");

        Assert.False(harness.Alarms.IsMuted);
        Assert.False(harness.ViewModel.IsMuted);
        Assert.Equal("", harness.ViewModel.MuteStatusText);
        Assert.Equal(2, harness.ViewModel.ActiveCount);
        Assert.True(harness.ViewModel.MuteCommand.CanExecute());
    }

    [Fact]
    public void Clear_all_removes_alarms_restores_empty_state_and_shows_toast()
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        harness.Alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Warning, "轴警告");
        harness.ViewModel.MuteCommand.Execute();

        harness.ViewModel.ClearAllCommand.Execute();

        Assert.Equal(1, harness.Alarms.ClearAllCalls);
        Assert.Empty(harness.Alarms.Active);
        Assert.Empty(harness.ViewModel.Alarms);
        Assert.Equal(0, harness.ViewModel.ActiveCount);
        Assert.Equal("0", harness.ViewModel.BadgeText);
        Assert.True(harness.ViewModel.IsEmpty);
        Assert.False(harness.ViewModel.IsMuted);
        Assert.Equal(AlarmPanelViewModel.EmptyStateText, harness.ViewModel.StatusText);
        Assert.False(harness.ViewModel.MuteCommand.CanExecute());
        Assert.False(harness.ViewModel.ClearAllCommand.CanExecute());
        Assert.Contains(harness.Toasts.Shown, item =>
            item.Message == AlarmPanelViewModel.ClearAllToastMessage && item.Kind == ToastKind.Success);
    }

    [Fact]
    public void Clear_all_does_not_suppress_a_later_reraise()
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        harness.ViewModel.ClearAllCommand.Execute();
        Assert.Empty(harness.ViewModel.Alarms);

        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");

        var row = Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal(AlarmCode.EmergencyStop, row.Code);
        Assert.Equal("急停按下", row.Message);
        Assert.True(harness.ViewModel.ClearAllCommand.CanExecute());
    }

    [Fact]
    public void Mute_and_clear_failures_show_error_toasts()
    {
        using var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.IoFault, AlarmSeverity.Error, "IO 故障");
        harness.Alarms.MuteException = new InvalidOperationException("蜂鸣器忙");

        harness.ViewModel.MuteCommand.Execute();

        Assert.Contains(harness.Toasts.Shown, item =>
            item.Kind == ToastKind.Error && item.Message.Contains("蜂鸣器忙", StringComparison.Ordinal));
        Assert.Contains("消音失败", harness.ViewModel.StatusText, StringComparison.Ordinal);

        harness.Alarms.MuteException = null;
        harness.Alarms.ClearAllException = new InvalidOperationException("清除被拒绝");
        harness.ViewModel.ClearAllCommand.Execute();

        Assert.Contains(harness.Toasts.Shown, item =>
            item.Kind == ToastKind.Error && item.Message.Contains("清除被拒绝", StringComparison.Ordinal));
        Assert.Single(harness.ViewModel.Alarms);
    }

    [Fact]
    public void Background_changed_event_is_queued_until_the_ui_dispatch_runs()
    {
        var pending = new List<Action>();
        using var harness = Harness.Create(dispatch: pending.Add);
        Assert.Empty(harness.ViewModel.Alarms);

        var raised = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            harness.Alarms.Raise(AlarmCode.CommunicationLost, AlarmSeverity.Critical, "通讯丢失");
            raised.Set();
        });
        thread.Start();
        Assert.True(raised.Wait(TimeSpan.FromSeconds(5)));
        thread.Join();

        Assert.Empty(harness.ViewModel.Alarms);
        Assert.Equal(0, harness.ViewModel.ActiveCount);
        Assert.NotEmpty(pending);

        foreach (var action in pending.ToArray())
        {
            action();
        }

        var row = Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal("通讯丢失", row.Message);
        Assert.Equal("严重", row.SeverityText);
        Assert.Equal("1", harness.ViewModel.BadgeText);
    }

    [Fact]
    public void Event_aggregator_alarm_changed_is_also_marshaled_to_the_dispatch_queue()
    {
        var pending = new List<Action>();
        using var harness = Harness.Create(dispatch: pending.Add);
        harness.Alarms.Raise(AlarmCode.RecipeLoadFailed, AlarmSeverity.Error, "配置加载失败");
        Assert.Empty(harness.ViewModel.Alarms);

        harness.Events.GetEvent<PubSubEvent<AlarmChangedEvent>>().Publish(
            new AlarmChangedEvent(harness.Alarms.Active, harness.Alarms.HighestSeverity, harness.Alarms.IsMuted));

        Assert.Empty(harness.ViewModel.Alarms);
        Assert.True(pending.Count >= 2);

        foreach (var action in pending.ToArray())
        {
            action();
        }

        Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal("错误", harness.ViewModel.Alarms[0].SeverityText);
    }

    [Fact]
    public void Unloaded_unsubscribes_and_loaded_resumes_live_updates()
    {
        using var harness = Harness.Create();
        Assert.Equal(1, harness.Alarms.SubscriberCount);

        harness.ViewModel.OnViewUnloaded();
        Assert.Equal(0, harness.Alarms.SubscriberCount);

        harness.Alarms.Raise(AlarmCode.PrecheckFailed, AlarmSeverity.Error, "预检失败");
        Assert.Empty(harness.ViewModel.Alarms);

        harness.ViewModel.OnViewLoaded();
        Assert.Equal(1, harness.Alarms.SubscriberCount);
        var row = Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal("预检失败", row.Message);
    }

    [Fact]
    public void Dispose_unsubscribes_and_ignores_later_alarm_events()
    {
        var harness = Harness.Create();
        harness.Alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Warning, "轴警告");
        Assert.Single(harness.ViewModel.Alarms);

        harness.ViewModel.Dispose();
        Assert.Equal(0, harness.Alarms.SubscriberCount);
        Assert.False(harness.ViewModel.MuteCommand.CanExecute());
        Assert.False(harness.ViewModel.ClearAllCommand.CanExecute());

        harness.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        harness.Events.GetEvent<PubSubEvent<AlarmChangedEvent>>().Publish(
            new AlarmChangedEvent(harness.Alarms.Active, harness.Alarms.HighestSeverity, harness.Alarms.IsMuted));

        Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal("轴警告", harness.ViewModel.Alarms[0].Message);

        harness.ViewModel.Dispose();
        harness.Dispose();
    }

    [Fact]
    public void Queued_dispatch_after_dispose_does_not_update_the_list()
    {
        var pending = new List<Action>();
        var harness = Harness.Create(dispatch: pending.Add);
        harness.Alarms.Raise(AlarmCode.HistoryWriteFailed, AlarmSeverity.Error, "历史写入失败");
        Assert.NotEmpty(pending);

        harness.ViewModel.Dispose();
        foreach (var action in pending.ToArray())
        {
            action();
        }

        Assert.Empty(harness.ViewModel.Alarms);
        harness.Dispose();
    }

    [Fact]
    public void Real_alarm_service_mute_and_clear_all_drive_the_sidebar()
    {
        var events = new EventAggregator();
        var alarms = new AlarmService(events);
        var toasts = new FakeToastService();
        using var viewModel = new AlarmPanelViewModel(alarms, toasts, events, action => action());

        alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        Assert.Single(viewModel.Alarms);
        Assert.True(viewModel.MuteCommand.CanExecute());

        viewModel.MuteCommand.Execute();
        Assert.True(alarms.IsMuted);
        Assert.True(viewModel.IsMuted);
        Assert.Single(alarms.Active);

        viewModel.ClearAllCommand.Execute();
        Assert.Empty(alarms.Active);
        Assert.False(alarms.IsMuted);
        Assert.True(viewModel.IsEmpty);

        alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停仍按下");
        var row = Assert.Single(viewModel.Alarms);
        Assert.Equal("急停仍按下", row.Message);
    }

    [Fact]
    public void Navigation_enter_refreshes_from_the_current_alarm_snapshot()
    {
        using var harness = Harness.Create();
        harness.ViewModel.OnViewUnloaded();
        harness.Alarms.Raise(AlarmCode.SafetyInterlock, AlarmSeverity.Critical, "安全回路断开");
        Assert.Empty(harness.ViewModel.Alarms);

        harness.ViewModel.OnNavigatedTo(null!);

        Assert.True(harness.ViewModel.IsActive);
        Assert.Single(harness.ViewModel.Alarms);
        Assert.Equal("安全回路断开", harness.ViewModel.Alarms[0].Message);
    }

    private sealed class Harness : IDisposable
    {
        private Harness(FakeAlarmService alarms, FakeToastService toasts, EventAggregator events, AlarmPanelViewModel viewModel)
        {
            Alarms = alarms;
            Toasts = toasts;
            Events = events;
            ViewModel = viewModel;
        }

        public FakeAlarmService Alarms { get; }

        public FakeToastService Toasts { get; }

        public EventAggregator Events { get; }

        public AlarmPanelViewModel ViewModel { get; }

        public static Harness Create(Func<DateTimeOffset>? clock = null, Action<Action>? dispatch = null)
        {
            var alarms = new FakeAlarmService(clock);
            var toasts = new FakeToastService();
            var events = new EventAggregator();
            var viewModel = new AlarmPanelViewModel(alarms, toasts, events, dispatch ?? (action => action()));
            return new Harness(alarms, toasts, events, viewModel);
        }

        public void Dispose() => ViewModel.Dispose();
    }

    private sealed class SteppingClock
    {
        private DateTimeOffset _now;

        public SteppingClock(DateTimeOffset start) => _now = start;

        public DateTimeOffset Next()
        {
            var current = _now;
            _now = _now.AddSeconds(1);
            return current;
        }
    }
}
