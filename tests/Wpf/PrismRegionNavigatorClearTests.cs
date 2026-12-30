using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Events;

namespace AgingTool.Tests.Wpf;

public class PrismRegionNavigatorClearTests
{
    [Fact]
    public void Clear_while_run_monitor_is_active_stops_polling_and_disposes_the_view_model()
    {
        using var harness = MonitorHarness.Create();
        harness.ViewModel.OnNavigatedTo(null!);
        Assert.True(harness.Timer.IsRunning);
        Assert.True(harness.ViewModel.IsCoordinatePolling);

        var manager = new FakeRegionManager();
        var region = new FakeRegion(RegionNames.ContentRegion);
        manager.Regions.Add(region);
        region.Add(new ViewHost { DataContext = harness.ViewModel });

        new PrismRegionNavigator(manager, SignedInEngineer()).Clear(RegionNames.ContentRegion);

        Assert.False(harness.Timer.IsRunning);
        Assert.False(harness.ViewModel.IsCoordinatePolling);
        Assert.False(harness.ViewModel.IsActive);
        Assert.Empty(region.Views.Cast<object>());

        harness.Events.GetEvent<PubSubEvent<RunEvent>>().Publish(new RunEvent
        {
            Time = DateTime.Now,
            Level = "Information",
            Message = "after-clear",
        });
        Assert.DoesNotContain(harness.ViewModel.Logs, row => row.Message == "after-clear");
        Assert.Throws<ObjectDisposedException>(() => harness.ViewModel.OnNavigatedTo(null!));
    }

    private static FakeAuthService SignedInEngineer()
    {
        var auth = new FakeAuthService();
        auth.SignIn("engineer", UserRole.Engineer);
        return auth;
    }

    private sealed class MonitorHarness : IDisposable
    {
        private MonitorHarness(
            RunMonitorViewModel viewModel,
            ManualCoordinateRefreshTimer timer,
            EventAggregator events)
        {
            ViewModel = viewModel;
            Timer = timer;
            Events = events;
        }

        public RunMonitorViewModel ViewModel { get; }

        public ManualCoordinateRefreshTimer Timer { get; }

        public EventAggregator Events { get; }

        public static MonitorHarness Create()
        {
            var engine = new FakeAgingEngine();
            var motion = new FakeMotionAdapter();
            motion.Connect();
            var auth = new FakeAuthService();
            auth.SignIn("engineer", UserRole.Engineer);
            SynchronizationContext.SetSynchronizationContext(new ImmediateSynchronizationContext());
            var timer = new ManualCoordinateRefreshTimer();
            var events = new EventAggregator();
            var viewModel = new RunMonitorViewModel(
                engine,
                motion,
                new FakeBurnInReportService(),
                auth,
                new FakeBurnInConfigStore(),
                new BurnInConfigDirtyState(),
                events,
                new RecordingDialogs(),
                new FakeToastService(),
                timer,
                action => action());
            return new MonitorHarness(viewModel, timer, events);
        }

        public void Dispose() => ViewModel.Dispose();
    }

    private sealed class ViewHost
    {
        public object? DataContext { get; set; }
    }
}
