using System.IO;
using System.Threading;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Events;
using Prism.Regions;

namespace AgingTool.Tests.Wpf;

public class RunMonitorViewModelTests
{
    [Fact]
    public async Task Start_stop_and_home_call_the_engine()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.ViewModel.OnNavigatedTo(null!);

        Assert.True(harness.ViewModel.StartCommand.CanExecute());
        Assert.True(harness.ViewModel.HomeCommand.CanExecute());
        Assert.False(harness.ViewModel.StopCommand.CanExecute());

        await harness.ViewModel.HomeAsync();
        Assert.Equal(1, harness.Engine.HomeCalls);

        await harness.ViewModel.StartAsync();
        Assert.Equal(1, harness.Engine.StartCalls);
        Assert.Equal(AgingEngineState.Running, harness.Engine.State);
        Assert.False(harness.ViewModel.StartCommand.CanExecute());
        Assert.True(harness.ViewModel.StopCommand.CanExecute());

        await harness.ViewModel.StopAsync();
        Assert.Equal(1, harness.Engine.StopCalls);
        Assert.Equal(AgingEngineState.Stopped, harness.Engine.State);
        Assert.True(harness.ViewModel.StartCommand.CanExecute());
    }

    [Fact]
    public void Start_and_home_require_connection_and_idle_state()
    {
        using var harness = Harness.Create(UserRole.Operator);
        harness.ViewModel.OnNavigatedTo(null!);

        Assert.False(harness.ViewModel.StartCommand.CanExecute());
        Assert.False(harness.ViewModel.HomeCommand.CanExecute());

        harness.Motion.Connect();
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.ViewModel.StartCommand.CanExecute());

        harness.Engine.SetState(AgingEngineState.Running);
        Assert.False(harness.ViewModel.StartCommand.CanExecute());
        Assert.False(harness.ViewModel.HomeCommand.CanExecute());
        Assert.True(harness.ViewModel.StopCommand.CanExecute());
    }

    [Fact]
    public void Run_log_keeps_the_latest_1000_lines()
    {
        using var harness = Harness.Create(UserRole.Admin);
        for (var index = 0; index < 1005; index++)
        {
            harness.Events.GetEvent<PubSubEvent<RunEvent>>().Publish(new RunEvent
            {
                Time = new DateTime(2026, 12, 23, 10, 0, 0).AddMilliseconds(index),
                Level = "Information",
                Message = "line-" + index,
            });
        }

        Assert.Equal(RunMonitorViewModel.LogLimit, harness.ViewModel.Logs.Count);
        Assert.Equal("line-5", harness.ViewModel.Logs[0].Message);
        Assert.Equal("line-1004", harness.ViewModel.Logs[^1].Message);
        Assert.Contains(".", harness.ViewModel.Logs[0].TimeText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Navigation_starts_and_stops_coordinate_polling()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.Motion.Config = new MotionConfigProjection
        {
            Axes = [new AxisInfo { Name = "X", HomeOrder = 1 }],
        };
        harness.Motion.SetAxes(new AxisStatus { Name = "X", CommandPosition = 1.25, IsHomed = true });

        Assert.False(harness.ViewModel.IsCoordinatePolling);
        Assert.False(harness.Timer.IsRunning);

        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.CoordinateRefresh;
        Assert.True(harness.ViewModel.IsCoordinatePolling);
        Assert.True(harness.Timer.IsRunning);
        Assert.Equal(1, harness.Motion.ReadAxisStatusCalls);
        Assert.Equal("X", Assert.Single(harness.ViewModel.Axes).Name);

        var readsAfterEnter = harness.Motion.ReadAxisStatusCalls;
        harness.ViewModel.OnNavigatedFrom(null!);
        Assert.False(harness.ViewModel.IsCoordinatePolling);
        Assert.False(harness.Timer.IsRunning);

        harness.Timer.Pulse();
        harness.ViewModel.RefreshCoordinates();
        Assert.Equal(readsAfterEnter, harness.Motion.ReadAxisStatusCalls);

        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.CoordinateRefresh;
        Assert.True(harness.Timer.IsRunning);
        harness.Motion.SetAxes(new AxisStatus { Name = "X", CommandPosition = 9.5, IsHomed = true });
        harness.Timer.Pulse();
        await harness.ViewModel.CoordinateRefresh;
        Assert.Equal(9.5, Assert.Single(harness.ViewModel.Axes).CommandPosition);

        harness.ViewModel.Dispose();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsCoordinatePolling);
    }

    [Fact]
    public void View_unload_pauses_polling_and_load_resumes_only_while_active()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.Timer.IsRunning);

        harness.ViewModel.OnViewUnloaded();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsCoordinatePolling);
        Assert.True(harness.ViewModel.IsActive);

        harness.ViewModel.OnViewLoaded();
        Assert.True(harness.Timer.IsRunning);
        Assert.True(harness.ViewModel.IsCoordinatePolling);

        harness.ViewModel.OnNavigatedFrom(null!);
        harness.ViewModel.OnViewLoaded();
        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsActive);
    }

    [Theory]
    [InlineData(UserRole.Operator, AgingEngineState.Idle, false)]
    [InlineData(UserRole.Engineer, AgingEngineState.Idle, false)]
    [InlineData(UserRole.Admin, AgingEngineState.Stopped, false)]
    [InlineData(UserRole.Operator, AgingEngineState.Running, true)]
    [InlineData(UserRole.Engineer, AgingEngineState.Running, true)]
    [InlineData(UserRole.Admin, AgingEngineState.Prechecking, true)]
    [InlineData(UserRole.Admin, AgingEngineState.Paused, true)]
    [InlineData(UserRole.Engineer, AgingEngineState.Stopping, true)]
    public void Line_station_is_editable_for_every_role_when_not_aging(
        UserRole role,
        AgingEngineState state,
        bool readOnly)
    {
        using var harness = Harness.Create(role);
        harness.Engine.SetState(state);
        harness.ViewModel.OnNavigatedTo(null!);

        Assert.Equal(readOnly, harness.ViewModel.IsLineStationReadOnly);
        Assert.Equal(!readOnly, harness.ViewModel.SaveLineStationCommand.CanExecute());
    }

    [Fact]
    public async Task Operator_can_save_line_station_when_idle()
    {
        using var harness = Harness.Create(UserRole.Operator);
        harness.Reports.LineStation = "L1";
        harness.ViewModel.OnNavigatedTo(null!);

        Assert.False(harness.ViewModel.IsLineStationReadOnly);
        harness.ViewModel.LineStation = "L2-S3";
        await harness.ViewModel.SaveLineStationAsync();
        Assert.Equal("L2-S3", harness.Reports.LineStation);
    }

    [Fact]
    public async Task Engineer_can_save_line_station_when_idle_and_rolls_back_on_failure()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Reports.LineStation = "L1";
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.Equal("L1", harness.ViewModel.LineStation);

        harness.ViewModel.LineStation = "L2-S3";
        await harness.ViewModel.SaveLineStationAsync();
        Assert.Equal("L2-S3", harness.Reports.LineStation);
        Assert.Equal("L2-S3", harness.ViewModel.LineStation);

        harness.ViewModel.LineStation = "  L2-S3  ";
        await harness.ViewModel.SaveLineStationAsync();
        Assert.Equal(["L2-S3"], harness.Reports.SavedValues);

        harness.Reports.SaveResult = AgingTool.Shared.Contracts.OperationResult.Fail("磁盘写入失败。");
        harness.ViewModel.LineStation = "L9";
        await harness.ViewModel.SaveLineStationAsync();
        Assert.Equal("L2-S3", harness.ViewModel.LineStation);
        Assert.Contains("磁盘写入失败。", harness.Dialogs.Informs);
    }

    [Fact]
    public async Task Dirty_config_start_defaults_to_no_and_does_not_call_the_engine()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.Dirty.SetDirty(true);
        harness.Dialogs.NextConfirmResult = ConfirmDialogPolicy.DefaultResult;
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.StartAsync();

        Assert.Equal(0, harness.Engine.StartCalls);
        Assert.Contains(RunMonitorViewModel.DirtyConfigConfirmMessage, harness.Dialogs.Confirms);
        Assert.False(ConfirmDialogPolicy.DefaultResult);
    }

    [Fact]
    public async Task Dirty_config_start_proceeds_only_after_explicit_yes()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.Dirty.SetDirty(true);
        harness.Dialogs.NextConfirmResult = true;
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.StartAsync();

        Assert.Equal(1, harness.Engine.StartCalls);
        Assert.Contains(RunMonitorViewModel.DirtyConfigConfirmMessage, harness.Dialogs.Confirms);
    }

    [Fact]
    public async Task Unhomed_axes_prompt_before_start_and_cancel_aborts()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.Motion.Config = new MotionConfigProjection
        {
            Axes = [new AxisInfo { Name = "X", HomeOrder = 1 }],
        };
        harness.Motion.SetAxes(new AxisStatus { Name = "X", IsHomed = false });
        harness.Dialogs.NextConfirmResult = false;
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.StartAsync();

        Assert.Equal(0, harness.Engine.HomeCalls);
        Assert.Equal(0, harness.Engine.StartCalls);
        Assert.Contains(RunMonitorViewModel.HomingGuideConfirmMessage, harness.Dialogs.Confirms);
    }

    [Fact]
    public async Task Safety_missing_home_is_rejected_with_a_prompt()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.Motion.SafetyConfigWarning = "安全输入配置不完整。";
        harness.ViewModel.OnNavigatedTo(null!);

        await harness.ViewModel.HomeAsync();

        Assert.Equal(0, harness.Engine.HomeCalls);
        Assert.Contains("安全输入配置不完整。", harness.Dialogs.Informs);
    }

    [Fact]
    public void Dashboard_updates_from_aging_run_event()
    {
        using var harness = Harness.Create(UserRole.Admin);
        harness.Config.Config.DryRun = true;
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.ViewModel.IsDryRun);

        harness.Events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(
            new AgingRunUpdatedEvent(new AgingRunData
            {
                State = AgingEngineState.Running,
                RunMode = AgingTool.Shared.Contracts.Recipe.RunMode.Cycle,
                CompletedCycles = 3,
                PlannedCycles = 10,
                Elapsed = TimeSpan.FromMinutes(2),
                EstimatedRemaining = TimeSpan.FromMinutes(8),
                Progress = 0.3,
                Message = "步骤 1",
                Stats = new AgingRunStats
                {
                    AccuracyChecks = 4,
                    AccuracyFails = 1,
                    AlarmCount = 2,
                    AxisCycles = 12,
                },
            }));

        Assert.Equal("运行中", harness.ViewModel.StateText);
        Assert.Equal("3 / 10", harness.ViewModel.CycleText);
        Assert.Equal(30, harness.ViewModel.ProgressPercent);
        Assert.Equal("Running", harness.ViewModel.ProgressKind);
        Assert.Equal(3, harness.ViewModel.PassCount);
        Assert.Equal(1, harness.ViewModel.FailCount);
        Assert.Equal(2, harness.ViewModel.AlarmCount);
        Assert.Equal("步骤 1", harness.ViewModel.MessageText);
    }

    [Fact]
    public async Task Coordinate_refresh_skips_a_tick_while_the_previous_read_is_running()
    {
        using var harness = Harness.Create(UserRole.Engineer);
        harness.Motion.Connect();
        harness.Motion.Config = new MotionConfigProjection
        {
            Axes = [new AxisInfo { Name = "X", HomeOrder = 1 }],
        };
        harness.Motion.SetAxes(new AxisStatus { Name = "X", CommandPosition = 1, IsHomed = true });
        harness.ViewModel.OnNavigatedTo(null!);
        await harness.ViewModel.CoordinateRefresh;

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Motion.ReadHold = hold;
        harness.Timer.Pulse();
        await WaitUntilAsync(() => harness.Motion.ConcurrentReads == 1);
        var reads = harness.Motion.ReadAxisStatusCalls;
        harness.Timer.Pulse();
        harness.ViewModel.RefreshCoordinates();
        Assert.Equal(reads, harness.Motion.ReadAxisStatusCalls);
        Assert.Equal(1, harness.Motion.MaxConcurrentReads);

        harness.Motion.SetAxes(new AxisStatus { Name = "X", CommandPosition = 8, IsHomed = true });
        hold.TrySetResult();
        await harness.ViewModel.CoordinateRefresh;
        await WaitUntilAsync(() => harness.ViewModel.Axes.Count == 1 && harness.ViewModel.Axes[0].CommandPosition == 8);
        Assert.Equal(8, Assert.Single(harness.ViewModel.Axes).CommandPosition);
    }

    [Fact]
    public void Monitor_timer_interval_is_500ms_and_debug_stays_200ms()
    {
        TimeSpan? monitor = null;
        TimeSpan? debug = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                monitor = new DispatcherCoordinateRefreshTimer(MotionLimits.MonitorCoordinateRefreshInterval).Interval;
                debug = new DispatcherCoordinateRefreshTimer().Interval;
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(error);
        Assert.Equal(TimeSpan.FromMilliseconds(500), monitor);
        Assert.Equal(TimeSpan.FromMilliseconds(200), debug);
        Assert.Equal(TimeSpan.FromMilliseconds(500), MotionLimits.MonitorCoordinateRefreshInterval);
        Assert.Equal(TimeSpan.FromMilliseconds(200), MotionLimits.DebugPollInterval);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgingTool.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("找不到 AgingTool.slnx。");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private sealed class Harness : IDisposable
    {
        private Harness(
            RunMonitorViewModel viewModel,
            FakeAgingEngine engine,
            FakeMotionAdapter motion,
            FakeBurnInReportService reports,
            FakeBurnInConfigStore config,
            BurnInConfigDirtyState dirty,
            RecordingDialogs dialogs,
            ManualCoordinateRefreshTimer timer,
            EventAggregator events)
        {
            ViewModel = viewModel;
            Engine = engine;
            Motion = motion;
            Reports = reports;
            Config = config;
            Dirty = dirty;
            Dialogs = dialogs;
            Timer = timer;
            Events = events;
        }

        public RunMonitorViewModel ViewModel { get; }

        public FakeAgingEngine Engine { get; }

        public FakeMotionAdapter Motion { get; }

        public FakeBurnInReportService Reports { get; }

        public FakeBurnInConfigStore Config { get; }

        public BurnInConfigDirtyState Dirty { get; }

        public RecordingDialogs Dialogs { get; }

        public ManualCoordinateRefreshTimer Timer { get; }

        public EventAggregator Events { get; }

        public static Harness Create(UserRole role)
        {
            var engine = new FakeAgingEngine();
            var motion = new FakeMotionAdapter();
            var reports = new FakeBurnInReportService();
            var config = new FakeBurnInConfigStore();
            var dirty = new BurnInConfigDirtyState();
            var dialogs = new RecordingDialogs();
            var timer = new ManualCoordinateRefreshTimer();
            SynchronizationContext.SetSynchronizationContext(new ImmediateSynchronizationContext());
            var events = new EventAggregator();
            var auth = new FakeAuthService();
            auth.SignIn(role.ToString().ToLowerInvariant(), role);
            var viewModel = new RunMonitorViewModel(
                engine,
                motion,
                reports,
                auth,
                config,
                dirty,
                events,
                dialogs,
                new FakeToastService(),
                timer,
                action => action());
            return new Harness(viewModel, engine, motion, reports, config, dirty, dialogs, timer, events);
        }

        public void Dispose() => ViewModel.Dispose();
    }
}
