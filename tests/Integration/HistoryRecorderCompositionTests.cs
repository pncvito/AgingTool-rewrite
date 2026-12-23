using AgingTool.Modules.History;
using AgingTool.Modules.Report;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using Prism.Events;

namespace AgingTool.Tests.Integration;

public class HistoryRecorderCompositionTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Fake_engine_events_persist_history_generate_excel_and_publish_report_event()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-recorder-e2e-").FullName;
        try
        {
            CopyTemplate(root);
            var clock = new FixedClock(Noon);
            var history = new HistoryService(root, clock);
            var report = new BurnInReportService(root, history, () => AgingEngineState.Idle, clock);
            var events = new EventAggregator();
            var recorder = new HistoryRecorder(history, events, container: null, report, logger: null, clock, root);

            AgingReportGeneratedEvent? generated = null;
            events.GetEvent<PubSubEvent<AgingReportGeneratedEvent>>().Subscribe(
                payload => generated = payload,
                ThreadOption.PublisherThread,
                keepSubscriberReferenceAlive: true);

            await recorder.StartAsync(CancellationToken.None);
            try
            {
                events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(new AgingRunUpdatedEvent(new AgingRunData
                {
                    RunId = "e2e-run",
                    State = AgingEngineState.Running,
                    Operator = "操作员",
                    RunMode = RunMode.Cycle,
                    CompletedCycles = 2,
                    PlannedCycles = 4,
                    Stats = new AgingRunStats { CycleCount = 2 },
                }));

                var finished = new AgingSessionRecord
                {
                    Id = "e2e-run",
                    Operator = "操作员",
                    RecipeName = "BurnIn",
                    MachineId = "1045-001",
                    MachineName = "EPIQC",
                    MachineType = "McBAC632E",
                    StartTime = Noon.AddHours(-1),
                    EndTime = Noon,
                    TotalCycles = 4,
                    CompletedCycles = 4,
                    IsSuccess = true,
                    FinalState = StoredFinalState.Completed,
                    RunMode = RunMode.Cycle,
                    Stats = new AgingRunStats { CycleCount = 4 },
                };
                events.GetEvent<PubSubEvent<AgingSessionFinishedEvent>>().Publish(new AgingSessionFinishedEvent(finished));

                await WaitForAsync(() =>
                    history.Query(new HistoryQuery()).Any(row => row.Id == "e2e-run" && row.EndTime is not null)
                    && File.Exists(AppPaths.Combine(root, AppPaths.DailyReportFile(new DateOnly(2026, 12, 15))))
                    && generated is { Success: true });
            }
            finally
            {
                await recorder.StopAsync(CancellationToken.None);
            }

            var stored = Assert.Single(history.Query(new HistoryQuery()));
            Assert.Equal("e2e-run", stored.Id);
            Assert.Equal(4, stored.CompletedCycles);
            Assert.Equal(StoredFinalState.Completed, stored.FinalState);
            Assert.Equal(Noon, stored.EndTime);

            var dayFile = AppPaths.Combine(root, AppPaths.HistoryFile(new DateOnly(2026, 12, 15)));
            Assert.True(File.Exists(dayFile));
            Assert.Contains("\"Id\": \"e2e-run\"", File.ReadAllText(dayFile), StringComparison.Ordinal);

            var reportPath = AppPaths.Combine(root, AppPaths.DailyReportFile(new DateOnly(2026, 12, 15)));
            Assert.True(File.Exists(reportPath));
            Assert.True(new FileInfo(reportPath).Length > 0);
            Assert.NotNull(generated);
            Assert.True(generated.Success);
            Assert.Equal(new DateOnly(2026, 12, 15), generated.Day);
            Assert.Equal(reportPath, generated.FilePath);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void CopyTemplate(string root)
    {
        var destination = AppPaths.Combine(root, AppPaths.ReportTemplateFile);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(TemplateSourcePath(), destination);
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

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Fail("等待历史落盘和报表生成超时。");
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
