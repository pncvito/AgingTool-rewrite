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
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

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
                var info = workbook.Worksheet("报表信息");
                var runs = workbook.Worksheet("联动老化运行记录");
                Assert.Equal("操作员", runs.Cell("M2").GetString());
                Assert.Equal(4, runs.Cell("G2").GetDouble());
                Assert.Equal("线体-1", info.Cell("B6").GetString());
                Assert.Equal(5000, info.Cell("B12").GetDouble());
                Assert.Equal(72, info.Cell("B13").GetDouble());
                Assert.Equal("1045-001", info.Cell("B4").GetString());
                Assert.Equal("EPIQC", info.Cell("B5").GetString());
                Assert.Equal("McBAC632E", info.Cell("B7").GetString());
                Assert.Equal("正常", runs.Cell("L2").GetString());
                Assert.Equal("BurnIn；循环模式，目标4轮；完成", runs.Cell("N2").GetString());
                Assert.Equal(new DateTime(2026, 12, 15), runs.Cell("B2").GetDateTime().Date);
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

            var startDayError = await Assert.ThrowsAsync<InvalidOperationException>(
                () => world.Report.GenerateAsync(new DateOnly(2026, 12, 14)));
            Assert.Contains("没有已结束的老化运行记录", startDayError.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(ReportPath(world.Root, new DateOnly(2026, 12, 14))));

            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));

            using var endDay = new XLWorkbook(ReportPath(world.Root, new DateOnly(2026, 12, 15)));
            var runs = endDay.Worksheet("联动老化运行记录");
            Assert.Equal("操作员", runs.Cell("M2").GetString());
            Assert.Equal(3, runs.Cell("G2").GetDouble());
            Assert.Equal(new DateTime(2026, 12, 14), runs.Cell("B2").GetDateTime().Date);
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

            var report = ReportPath(world.Root, new DateOnly(2026, 12, 15));
            using var workbook = new XLWorkbook(report);
            var sheet = workbook.Worksheet(AccuracySheetStreamer.SheetName);
            Assert.Equal(ReportWorkbook.AccuracyHeaders, Enumerable.Range(1, 18).Select(column => sheet.Cell(1, column).GetString()).ToArray());
            Assert.Equal(1, sheet.Cell(2, 1).GetDouble());
            Assert.Equal("Y", sheet.Cell(2, 7).GetString());
            Assert.Equal("Z", sheet.Cell(3, 7).GetString());
            Assert.Equal("W", sheet.Cell(4, 7).GetString());
            Assert.True(sheet.Cell(5, 7).IsEmpty());
            Assert.Equal(2, sheet.Cell(2, 5).GetDouble());
            Assert.Equal(4, sheet.Cell(4, 5).GetDouble());
            Assert.Equal(2, sheet.Cell(2, 4).GetDouble());
            Assert.Equal("Pass", sheet.Cell(2, 18).GetString());
            Assert.Equal("白班", sheet.Cell(2, 3).GetString());
            Assert.Equal("空载", sheet.Cell(2, 12).GetString());
            Assert.Equal(8, sheet.Column(1).Width);
            Assert.Equal(20, sheet.Column(2).Width);
            Assert.Equal(10, sheet.Column(18).Width);
            Assert.Equal("A1:R4", ReadDimension(report));
            AssertStreamedStylesMatchFirstDataRow(report);
            AssertOpenXmlValid(report);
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
    public async Task Empty_day_throws_and_short_zero_cycle_stops_are_omitted()
    {
        var world = Create();
        try
        {
            var empty = await Assert.ThrowsAsync<InvalidOperationException>(
                () => world.Report.GenerateAsync(new DateOnly(2026, 12, 15)));
            Assert.Contains("没有已结束的老化运行记录，无法生成报表", empty.Message, StringComparison.Ordinal);
            Assert.StartsWith("当天", empty.Message, StringComparison.Ordinal);

            var shortStop = Finished("short-stop", Noon.AddSeconds(-2), Noon, cycles: 0, success: true);
            shortStop.FinalState = StoredFinalState.Stopped;
            shortStop.IsSuccess = false;
            await world.History.RecordSessionAsync(shortStop);

            var failed = Finished("failed-short", Noon.AddSeconds(-1), Noon, cycles: 0, success: false);
            failed.FailureReason = "轴报警";
            failed.Stats.AlarmCount = 2;
            failed.Stats.AccuracyFails = 1;
            await world.History.RecordSessionAsync(failed);

            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));
            using var workbook = new XLWorkbook(ReportPath(world.Root, new DateOnly(2026, 12, 15)));
            var runs = workbook.Worksheet("联动老化运行记录");
            Assert.Equal(0, runs.Cell("G2").GetDouble());
            Assert.Equal("报警2次；定位超差1次；轴报警", runs.Cell("J2").GetString());
            Assert.Equal("异常", runs.Cell("L2").GetString());
            Assert.True(string.IsNullOrEmpty(runs.Cell("M3").GetString()));
        }
        finally
        {
            world.Dispose();
        }
    }

    [Fact]
    public async Task User_stop_is_not_an_anomaly_and_notes_include_mode_text()
    {
        var world = Create();
        try
        {
            var stopped = Finished("user-stop", Noon.AddHours(-1), Noon, cycles: 2, success: false);
            stopped.FinalState = StoredFinalState.Stopped;
            stopped.FailureReason = "操作员停止";
            stopped.DryRun = true;
            await world.History.RecordSessionAsync(stopped);

            await world.Report.GenerateAsync(new DateOnly(2026, 12, 15));
            using var workbook = new XLWorkbook(ReportPath(world.Root, new DateOnly(2026, 12, 15)));
            var runs = workbook.Worksheet("联动老化运行记录");
            Assert.True(string.IsNullOrEmpty(runs.Cell("J2").GetString()));
            Assert.Equal("正常", runs.Cell("L2").GetString());
            Assert.Equal("BurnIn；循环模式，目标2轮；试运行；停止", runs.Cell("N2").GetString());
            Assert.Equal("0.0", runs.Cell("F2").Style.NumberFormat.Format);
            Assert.Equal(1.0, runs.Cell("F2").GetDouble());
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

    private static string ReadDimension(string workbookPath)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(workbookPath);
        var entry = archive.GetEntry("xl/workbook.xml") ?? throw new InvalidOperationException("缺少 workbook.xml。");
        using var workbookStream = entry.Open();
        using var workbookReader = new StreamReader(workbookStream);
        var workbookXml = workbookReader.ReadToEnd();
        var sheetMatch = System.Text.RegularExpressions.Regex.Match(
            workbookXml,
            "<[^>]*name=\"定位精度记录\"[^>]*>");
        Assert.True(sheetMatch.Success, workbookXml);
        var idMatch = System.Text.RegularExpressions.Regex.Match(sheetMatch.Value, "r:id=\"([^\"]+)\"");
        Assert.True(idMatch.Success, sheetMatch.Value);
        var rels = archive.GetEntry("xl/_rels/workbook.xml.rels") ?? throw new InvalidOperationException("缺少 workbook 关系。");
        using var relStream = rels.Open();
        using var relReader = new StreamReader(relStream);
        var relXml = relReader.ReadToEnd();
        var targetMatch = System.Text.RegularExpressions.Regex.Match(
            relXml,
            $"Id=\"{idMatch.Groups[1].Value}\"[^>]*Target=\"([^\"]+)\"");
        if (!targetMatch.Success)
        {
            targetMatch = System.Text.RegularExpressions.Regex.Match(
                relXml,
                $"Target=\"([^\"]+)\"[^>]*Id=\"{idMatch.Groups[1].Value}\"");
        }

        Assert.True(targetMatch.Success, relXml);
        var target = targetMatch.Groups[1].Value.Replace('\\', '/');
        var sheetPath = target.StartsWith("/xl/", StringComparison.Ordinal)
            ? target.TrimStart('/')
            : target.StartsWith("xl/", StringComparison.Ordinal)
                ? target
                : "xl/" + target.TrimStart('/');
        var sheet = archive.GetEntry(sheetPath) ?? throw new InvalidOperationException("缺少精度页。");
        using var sheetStream = sheet.Open();
        using var sheetReader = new StreamReader(sheetStream);
        var sheetXml = sheetReader.ReadToEnd();
        var dimension = System.Text.RegularExpressions.Regex.Match(sheetXml, "dimension ref=\"([^\"]+)\"");
        Assert.True(dimension.Success);
        return dimension.Groups[1].Value;
    }

    private static void AssertOpenXmlValid(string workbookPath)
    {
        using var document = SpreadsheetDocument.Open(workbookPath, false);
        var errors = new OpenXmlValidator().Validate(document).ToArray();
        Assert.True(
            errors.Length == 0,
            string.Join(Environment.NewLine, errors.Select(error => error.Description + " @ " + error.Path?.XPath)));
    }

    private static void AssertStreamedStylesMatchFirstDataRow(string workbookPath)
    {
        var sheetXml = ReadAccuracySheetXml(workbookPath);
        foreach (var column in new[] { "A", "B", "I", "J", "K", "P", "Q" })
        {
            var first = CellStyle(sheetXml, column + "2");
            Assert.False(string.IsNullOrEmpty(first), column + "2 缺少样式。");
            Assert.Equal(first, CellStyle(sheetXml, column + "3"));
            Assert.Equal(first, CellStyle(sheetXml, column + "4"));
        }

        using var workbook = new XLWorkbook(workbookPath);
        var sheet = workbook.Worksheet(AccuracySheetStreamer.SheetName);
        Assert.Equal(sheet.Cell(2, 2).Style.DateFormat.Format, sheet.Cell(3, 2).Style.DateFormat.Format);
        Assert.Equal("0.000", sheet.Cell(3, 9).Style.NumberFormat.Format);
        Assert.Equal("0.000", sheet.Cell(3, 10).Style.NumberFormat.Format);
        Assert.Equal("0.000", sheet.Cell(3, 11).Style.NumberFormat.Format);
        Assert.Equal("0.0000", sheet.Cell(3, 16).Style.NumberFormat.Format);
        Assert.Equal("0.0000", sheet.Cell(3, 17).Style.NumberFormat.Format);
        Assert.Equal(sheet.Cell(2, 2).GetDateTime().AddHours(0.5), sheet.Cell(3, 2).GetDateTime());
    }

    private static string CellStyle(string sheetXml, string reference)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            sheetXml,
            $"<(?:x:)?c\\b[^>]*\\br=\"{reference}\"[^>]*/?>");
        Assert.True(match.Success, reference + " " + sheetXml);
        var style = System.Text.RegularExpressions.Regex.Match(match.Value, "\\bs=\"(\\d+)\"");
        return style.Success ? style.Groups[1].Value : "";
    }

    private static string ReadAccuracySheetXml(string workbookPath)
    {
        using var archive = System.IO.Compression.ZipFile.OpenRead(workbookPath);
        var entry = archive.GetEntry("xl/workbook.xml") ?? throw new InvalidOperationException("缺少 workbook.xml。");
        using var workbookStream = entry.Open();
        using var workbookReader = new StreamReader(workbookStream);
        var workbookXml = workbookReader.ReadToEnd();
        var sheetMatch = System.Text.RegularExpressions.Regex.Match(
            workbookXml,
            "<[^>]*name=\"定位精度记录\"[^>]*>");
        Assert.True(sheetMatch.Success, workbookXml);
        var idMatch = System.Text.RegularExpressions.Regex.Match(sheetMatch.Value, "r:id=\"([^\"]+)\"");
        Assert.True(idMatch.Success, sheetMatch.Value);
        var rels = archive.GetEntry("xl/_rels/workbook.xml.rels") ?? throw new InvalidOperationException("缺少 workbook 关系。");
        using var relStream = rels.Open();
        using var relReader = new StreamReader(relStream);
        var relXml = relReader.ReadToEnd();
        var targetMatch = System.Text.RegularExpressions.Regex.Match(
            relXml,
            $"Id=\"{idMatch.Groups[1].Value}\"[^>]*Target=\"([^\"]+)\"");
        if (!targetMatch.Success)
        {
            targetMatch = System.Text.RegularExpressions.Regex.Match(
                relXml,
                $"Target=\"([^\"]+)\"[^>]*Id=\"{idMatch.Groups[1].Value}\"");
        }

        Assert.True(targetMatch.Success, relXml);
        var target = targetMatch.Groups[1].Value.Replace('\\', '/');
        var sheetPath = target.StartsWith("/xl/", StringComparison.Ordinal)
            ? target.TrimStart('/')
            : target.StartsWith("xl/", StringComparison.Ordinal)
                ? target
                : "xl/" + target.TrimStart('/');
        var sheet = archive.GetEntry(sheetPath) ?? throw new InvalidOperationException("缺少精度页。");
        using var sheetStream = sheet.Open();
        using var sheetReader = new StreamReader(sheetStream);
        return sheetReader.ReadToEnd();
    }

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
