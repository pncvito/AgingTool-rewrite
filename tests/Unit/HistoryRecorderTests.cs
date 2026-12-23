using AgingTool.Modules.History;
using AgingTool.Modules.Report;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using Prism.Events;

namespace AgingTool.Tests.Unit;

public class HistoryRecorderTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Subscriptions_still_fire_after_forced_gc()
    {
        await using var world = RecorderWorld.Create();
        await world.Recorder.StartAsync(CancellationToken.None);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        world.PublishProgress("gc-run", completedCycles: 3);
        await world.WaitForAsync(() => world.History.Query(new HistoryQuery()).Any(row => row.Id == "gc-run"));

        var stored = Assert.Single(world.History.Query(new HistoryQuery()), row => row.Id == "gc-run");
        Assert.Equal(3, stored.CompletedCycles);
        Assert.Null(stored.EndTime);
        await world.Recorder.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Startup_backfill_runs_before_live_subscriptions()
    {
        await using var world = RecorderWorld.Create();
        await world.History.RecordSessionAsync(OpenSession("open-run", Noon.AddHours(-2)));

        var publishedDuringRecover = false;
        world.History.OnRecovering = () =>
        {
            publishedDuringRecover = true;
            world.PublishProgress("during-recover", completedCycles: 1);
        };

        await world.Recorder.StartAsync(CancellationToken.None);
        await world.Recorder.StopAsync(CancellationToken.None);

        Assert.True(publishedDuringRecover);
        var recovered = Assert.Single(world.History.Query(new HistoryQuery()), row => row.Id == "open-run");
        Assert.Equal(StoredFinalState.Interrupted, recovered.FinalState);
        Assert.DoesNotContain(world.History.Query(new HistoryQuery()), row => row.Id == "during-recover");
        Assert.True(File.Exists(world.ReportPath(new DateOnly(2026, 12, 15))));
    }

    [Fact]
    public async Task StopAsync_drains_queued_progress_finish_and_report()
    {
        await using var world = RecorderWorld.Create();
        await world.Recorder.StartAsync(CancellationToken.None);

        world.PublishProgress("drain-run", completedCycles: 1);
        world.PublishProgress("drain-run", completedCycles: 4);
        world.PublishFinished(Finished("drain-run", Noon.AddHours(-1), Noon, cycles: 4));

        await world.Recorder.StopAsync(CancellationToken.None);

        var stored = Assert.Single(world.History.Query(new HistoryQuery()), row => row.Id == "drain-run");
        Assert.Equal(4, stored.CompletedCycles);
        Assert.Equal(Noon, stored.EndTime);
        Assert.Equal(StoredFinalState.Completed, stored.FinalState);
        Assert.True(File.Exists(world.ReportPath(new DateOnly(2026, 12, 15))));
        Assert.Contains(world.Reports, item => item.Success && item.Day == new DateOnly(2026, 12, 15));
    }

    [Fact]
    public async Task Report_generation_failure_does_not_stop_later_writes()
    {
        await using var world = RecorderWorld.Create(copyTemplate: false);
        await world.Recorder.StartAsync(CancellationToken.None);

        world.PublishFinished(Finished("fail-report", Noon.AddHours(-1), Noon, cycles: 2));
        await world.WaitForAsync(() => world.History.Query(new HistoryQuery()).Any(row => row.Id == "fail-report"));

        world.PublishProgress("after-fail", completedCycles: 1);
        await world.WaitForAsync(() => world.History.Query(new HistoryQuery()).Any(row => row.Id == "after-fail"));

        Assert.False(File.Exists(world.ReportPath(new DateOnly(2026, 12, 15))));
        Assert.DoesNotContain(world.Reports, item => item.Success);
        await world.Recorder.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Rapid_progress_then_finish_keeps_the_final_record()
    {
        await using var world = RecorderWorld.Create();
        await world.Recorder.StartAsync(CancellationToken.None);

        for (var cycle = 1; cycle <= 20; cycle++)
        {
            world.PublishProgress("race-run", cycle);
        }

        world.PublishFinished(Finished("race-run", Noon.AddMinutes(-10), Noon, cycles: 20));
        await world.Recorder.StopAsync(CancellationToken.None);

        var stored = Assert.Single(world.History.Query(new HistoryQuery()), row => row.Id == "race-run");
        Assert.Equal(20, stored.CompletedCycles);
        Assert.Equal(StoredFinalState.Completed, stored.FinalState);
        Assert.NotNull(stored.EndTime);
    }

    private static AgingSessionRecord OpenSession(string id, DateTimeOffset start) => new()
    {
        Id = id,
        Operator = "操作员",
        RecipeName = "BurnIn",
        MachineId = "1045-001",
        MachineName = "EPIQC",
        MachineType = "McBAC632E",
        StartTime = start,
        RunMode = RunMode.Cycle,
        TotalCycles = 4,
        CompletedCycles = 2,
        Stats = new AgingRunStats { CycleCount = 2, AvgCycleSeconds = 30 },
    };

    private static AgingSessionRecord Finished(string id, DateTimeOffset start, DateTimeOffset end, int cycles) => new()
    {
        Id = id,
        Operator = "操作员",
        RecipeName = "BurnIn",
        MachineId = "1045-001",
        MachineName = "EPIQC",
        MachineType = "McBAC632E",
        StartTime = start,
        EndTime = end,
        TotalCycles = cycles,
        CompletedCycles = cycles,
        IsSuccess = true,
        FinalState = StoredFinalState.Completed,
        RunMode = RunMode.Cycle,
        Stats = new AgingRunStats { CycleCount = cycles },
    };

    private sealed class RecorderWorld : IAsyncDisposable
    {
        private readonly string _root;
        private readonly EventAggregator _events;
        private readonly SubscriptionToken _reportToken;

        private RecorderWorld(
            string root,
            TrackingHistoryService history,
            EventAggregator events,
            HistoryRecorder recorder)
        {
            _root = root;
            History = history;
            _events = events;
            Recorder = recorder;
            _reportToken = _events.GetEvent<PubSubEvent<AgingReportGeneratedEvent>>().Subscribe(
                payload => Reports.Add(payload),
                ThreadOption.PublisherThread,
                keepSubscriberReferenceAlive: true);
        }

        public TrackingHistoryService History { get; }

        public HistoryRecorder Recorder { get; }

        public List<AgingReportGeneratedEvent> Reports { get; } = [];

        public static RecorderWorld Create(bool copyTemplate = true)
        {
            var root = Directory.CreateTempSubdirectory("agingtool-recorder-").FullName;
            if (copyTemplate)
            {
                var destination = AppPaths.Combine(root, AppPaths.ReportTemplateFile);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(TemplateSourcePath(), destination);
            }

            var clock = new FixedClock(Noon);
            var history = new TrackingHistoryService(new HistoryService(root, clock));
            var report = new BurnInReportService(root, history, () => AgingEngineState.Idle, clock);
            var events = new EventAggregator();
            var recorder = new HistoryRecorder(history, events, container: null, report, logger: null, clock, root);
            return new RecorderWorld(root, history, events, recorder);
        }

        public string ReportPath(DateOnly day) => AppPaths.Combine(_root, AppPaths.DailyReportFile(day));

        public void PublishProgress(string runId, int completedCycles)
        {
            _events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(new AgingRunUpdatedEvent(new AgingRunData
            {
                RunId = runId,
                State = AgingEngineState.Running,
                Operator = "操作员",
                RunMode = RunMode.Cycle,
                CompletedCycles = completedCycles,
                PlannedCycles = 20,
                Stats = new AgingRunStats { CycleCount = completedCycles },
            }));
        }

        public void PublishFinished(AgingSessionRecord session) =>
            _events.GetEvent<PubSubEvent<AgingSessionFinishedEvent>>().Publish(new AgingSessionFinishedEvent(session));

        public async Task WaitForAsync(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (condition())
                {
                    return;
                }

                await Task.Delay(20);
            }

            Assert.Fail("等待历史记录器写入超时。");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Recorder.StopAsync(CancellationToken.None);
            }
            catch (Exception)
            {
            }

            _reportToken.Dispose();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private static string TemplateSourcePath()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "Modules", "Report", "Templates", "BurnInReportTemplate.xlsx");
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException("找不到报表模板。");
        }
    }

    internal sealed class TrackingHistoryService : IHistoryService
    {
        private readonly IHistoryService _inner;

        public TrackingHistoryService(IHistoryService inner) => _inner = inner;

        public Action? OnRecovering { get; set; }

        public Task RecordSessionAsync(AgingSessionRecord session, CancellationToken cancellationToken = default) =>
            _inner.RecordSessionAsync(session, cancellationToken);

        public IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query) => _inner.Query(query);

        public IReadOnlyList<AccuracyRecord>? GetAccuracy(string runId) => _inner.GetAccuracy(runId);

        public int DeleteExpiredAccuracy() => _inner.DeleteExpiredAccuracy();

        public async Task<IReadOnlyList<AgingSessionRecord>> RecoverInterruptedAsync(
            EndDayReportRefresh? refreshEndDayReport = null,
            CancellationToken cancellationToken = default)
        {
            OnRecovering?.Invoke();
            return await _inner.RecoverInterruptedAsync(refreshEndDayReport, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
