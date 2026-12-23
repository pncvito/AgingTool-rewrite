using System.Security.Cryptography;
using System.Text.Json;
using AgingTool.Modules.History;
using AgingTool.Modules.Report;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Contracts.Report;
using AgingTool.Shared.Infrastructure;
using ClosedXML.Excel;

namespace AgingTool.Tests.Unit;

public class BurnInReportServiceTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private const string TemplateSha256 = "a1baf3dd4cf9e7e94fdfed3c4a9f7832ce76385a4b7eb548e2098bb43ad50667";

    [Fact]
    public void Template_file_matches_the_original_sha256()
    {
        var path = TemplateSourcePath();
        Assert.True(File.Exists(path));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        Assert.Equal(TemplateSha256, hash);
    }

    [Fact]
    public async Task Generate_writes_the_end_day_report_and_overwrites_the_same_file()
    {
        var world = Create();
        try
        {
            Assert.True((await world.Report.SaveLineStationAsync("线体-1")).Success);
            await world.History.RecordSessionAsync(Finished(
                "run-a",
                Noon.AddHours(-2),
                Noon.AddHours(-1),
                cycles: 4,
                success: true));

            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));

            var report = ReportPath(world.Root, new DateOnly(2026, 12, 15));
            Assert.True(File.Exists(report));
            using (var workbook = new XLWorkbook(report))
            {
                Assert.Equal("操作员", workbook.Worksheet("联动老化运行记录").Cell("M2").GetString());
                Assert.Equal(4, workbook.Worksheet("联动老化运行记录").Cell("G2").GetDouble());
                Assert.Equal("线体-1", workbook.Worksheet("报表信息").Cell("B6").GetString());
            }

            await world.History.RecordSessionAsync(Finished(
                "run-b",
                Noon.AddMinutes(-30),
                Noon.AddMinutes(-10),
                cycles: 7,
                success: true));
            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));

            using var again = new XLWorkbook(report);
            var sheet = again.Worksheet("联动老化运行记录");
            Assert.Equal(4, sheet.Cell("G2").GetDouble());
            Assert.Equal(7, sheet.Cell("G3").GetDouble());
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(report)!, "BurnInReport_20261215_*.xlsx"));
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task Missing_template_throws_file_not_found()
    {
        var world = Create(copyTemplate: false);
        try
        {
            var error = await Assert.ThrowsAsync<FileNotFoundException>(
                () => world.Report.GenerateAsync(new DateOnly(2026, 12, 15)));
            Assert.Contains("BurnInReportTemplate.xlsx", error.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(ReportPath(world.Root, new DateOnly(2026, 12, 15))));
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task Cross_midnight_run_belongs_to_the_end_date_report()
    {
        var world = Create();
        try
        {
            var start = new DateTimeOffset(2026, 12, 14, 23, 0, 0, TimeSpan.Zero);
            var end = new DateTimeOffset(2026, 12, 15, 1, 30, 0, TimeSpan.Zero);
            await world.History.RecordSessionAsync(Finished("cross-day", start, end, cycles: 3, success: true));

            await world.Report.GenerateAsync(new DateOnly(2026, 12, 14));
            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));

            using (var startDay = new XLWorkbook(ReportPath(world.Root, new DateOnly(2026, 12, 14))))
            {
                Assert.True(string.IsNullOrEmpty(startDay.Worksheet("联动老化运行记录").Cell("M2").GetString()));
                Assert.True(startDay.Worksheet("联动老化运行记录").Cell("G2").IsEmpty());
            }

            using var endDay = new XLWorkbook(ReportPath(world.Root, new DateOnly(2026, 12, 15)));
            var runs = endDay.Worksheet("联动老化运行记录");
            Assert.Equal("操作员", runs.Cell("M2").GetString());
            Assert.Equal(3, runs.Cell("G2").GetDouble());
            Assert.Equal(new DateTime(2026, 12, 15), runs.Cell("B2").GetDateTime().Date);
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task Accuracy_sheet_keeps_the_latest_rows_and_streams_rows_after_the_first()
    {
        var world = Create(accuracyRowLimit: 3);
        try
        {
            var session = Finished("acc-run", Noon.AddHours(-3), Noon.AddHours(-1), cycles: 2, success: true);
            session.AccuracyRecords =
            [
                Accuracy(Noon.AddHours(-3), 1, "X", 0.01),
                Accuracy(Noon.AddHours(-2), 2, "Y", 0.02),
                Accuracy(Noon.AddHours(-1.5), 3, "Z", 0.03),
                Accuracy(Noon.AddHours(-1.2), 4, "W", 0.04),
            ];
            await world.History.RecordSessionAsync(session);

            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));

            using var workbook = new XLWorkbook(ReportPath(world.Root, new DateOnly(2026, 12, 15)));
            var sheet = workbook.Worksheet(AccuracySheetStreamer.SheetName);
            Assert.Equal("时间", sheet.Cell(1, 1).GetString());
            Assert.Equal("Y", sheet.Cell(2, 4).GetString());
            Assert.Equal("Z", sheet.Cell(3, 4).GetString());
            Assert.Equal("W", sheet.Cell(4, 4).GetString());
            Assert.True(sheet.Cell(5, 4).IsEmpty());
            Assert.Equal(2, sheet.Cell(2, 2).GetDouble());
            Assert.Equal(4, sheet.Cell(4, 2).GetDouble());
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task Locked_report_file_throws_and_does_not_write_an_alternate_copy()
    {
        var world = Create();
        try
        {
            await world.History.RecordSessionAsync(Finished(
                "lock-run",
                Noon.AddHours(-1),
                Noon,
                cycles: 1,
                success: true));
            var day = new DateOnly(2026, 12, 15);
            await world.Report.GenerateAsync(day);
            var report = ReportPath(world.Root, day);
            var before = File.ReadAllBytes(report);

            await using (var locked = new FileStream(report, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var error = await Assert.ThrowsAsync<IOException>(() => world.Report.GenerateAsync(day));
                Assert.Contains("正在使用", error.Message, StringComparison.Ordinal);
            }

            Assert.Equal(before, File.ReadAllBytes(report));
            var extras = Directory.GetFiles(Path.Combine(world.Root, "Burnin", "Report"), "BurnInReport_*.xlsx")
                .Where(path => !path.EndsWith("BurnInReport_20261215.xlsx", StringComparison.Ordinal))
                .ToArray();
            Assert.Empty(extras);
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task Settings_json_round_trips_line_station_and_failed_save_keeps_the_previous_value()
    {
        var world = Create();
        try
        {
            Assert.Equal("", world.Report.LineStation);
            var saved = await world.Report.SaveLineStationAsync(" 一线/A站 ");
            Assert.True(saved.Success);
            Assert.Equal(" 一线/A站 ", world.Report.LineStation);

            var path = AppPaths.Combine(world.Root, AppPaths.SettingsFile);
            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                Assert.Equal(" 一线/A站 ", document.RootElement.GetProperty("LineStation").GetString());
            }

            var reloaded = new BurnInReportService(
                world.Root,
                world.History,
                () => AgingEngineState.Idle,
                world.Clock);
            Assert.Equal(" 一线/A站 ", reloaded.LineStation);

            File.Delete(path);
            Directory.CreateDirectory(path);
            var failed = await world.Report.SaveLineStationAsync("二线");
            Assert.False(failed.Success);
            Assert.Equal(" 一线/A站 ", world.Report.LineStation);
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task Save_line_station_is_rejected_while_aging_is_active_and_serializes_writes()
    {
        var state = AgingEngineState.Running;
        var world = Create(readState: () => state);
        try
        {
            var refused = await world.Report.SaveLineStationAsync("运行中");
            Assert.False(refused.Success);
            Assert.Equal("", world.Report.LineStation);
            Assert.False(File.Exists(AppPaths.Combine(world.Root, AppPaths.SettingsFile)));

            state = AgingEngineState.Idle;
            var first = world.Report.SaveLineStationAsync("一");
            var second = world.Report.SaveLineStationAsync("二");
            var results = await Task.WhenAll(first, second);
            Assert.All(results, result => Assert.True(result.Success));
            Assert.Equal("二", world.Report.LineStation);
            using var document = JsonDocument.Parse(File.ReadAllText(AppPaths.Combine(world.Root, AppPaths.SettingsFile)));
            Assert.Equal("二", document.RootElement.GetProperty("LineStation").GetString());
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task History_csv_starts_with_bom_and_escapes_formula_leads()
    {
        var world = Create();
        try
        {
            var session = Finished("csv-run", Noon.AddHours(-1), Noon, cycles: 1, success: false);
            session.Operator = "=1+1";
            session.FailureReason = "+alarm";
            await world.History.RecordSessionAsync(session);

            var csv = Path.Combine(world.Root, "history.csv");
            var result = await world.Report.ExportHistoryCsvAsync(new HistoryQuery(), csv);
            Assert.True(result.Success);

            var bytes = File.ReadAllBytes(csv);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            var text = CsvField.Utf8Bom.GetString(bytes);
            Assert.Contains("'=1+1", text, StringComparison.Ordinal);
            Assert.Contains("'+alarm", text, StringComparison.Ordinal);
        }
        finally
        {
            world.Dispose();
        }
    }

    private static World Create(
        bool copyTemplate = true,
        int? accuracyRowLimit = null,
        Func<AgingEngineState>? readState = null)
    {
        var root = Directory.CreateTempSubdirectory("agingtool-report-").FullName;
        if (copyTemplate)
        {
            var destination = AppPaths.Combine(root, AppPaths.ReportTemplateFile);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(TemplateSourcePath(), destination);
        }

        var clock = new FixedClock(Noon);
        var history = new HistoryService(root, clock);
        var report = new BurnInReportService(
            root,
            history,
            readState ?? (() => AgingEngineState.Idle),
            clock,
            accuracyRowLimit);
        return new World(root, history, report, clock);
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

    private static string ReportPath(string root, DateOnly day) =>
        AppPaths.Combine(root, AppPaths.DailyReportFile(day));

    private static AgingSessionRecord Finished(
        string id,
        DateTimeOffset start,
        DateTimeOffset end,
        int cycles,
        bool success) => new()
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
        IsSuccess = success,
        FinalState = success ? StoredFinalState.Completed : StoredFinalState.Failed,
        RunMode = RunMode.Cycle,
        Stats = new AgingRunStats { CycleCount = cycles },
    };

    private static AccuracyRecord Accuracy(DateTimeOffset time, int cycle, string axis, double deviation) => new()
    {
        Time = time.UtcDateTime,
        Cycle = cycle,
        AxisId = cycle,
        AxisName = axis,
        AxisGroup = "G1",
        Target = "End",
        TargetPos = 10,
        ActualPos = 10 + deviation,
        Deviation = deviation,
        Pass = deviation < 0.05,
        SpeedName = "WorkSpeed",
        SpeedValue = 20,
        LoadStatus = AxisLoadStatus.NoLoad,
    };

    private sealed class World(string root, HistoryService history, BurnInReportService report, FixedClock clock) : IDisposable
    {
        public string Root { get; } = root;

        public HistoryService History { get; } = history;

        public BurnInReportService Report { get; } = report;

        public FixedClock Clock { get; } = clock;

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
