using System.Text.Json;
using AgingTool.Modules.Audit;
using AgingTool.Modules.Auth;
using AgingTool.Modules.History;
using AgingTool.Modules.Motion;
using AgingTool.Modules.Recipe;
using AgingTool.Modules.Report;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Fakes;
using ClosedXML.Excel;

namespace AgingTool.Tests.Unit;

/// <summary>
/// SPEC §8.1 golden-file compatibility. Fixtures under Fixtures/T31 were produced by the
/// original Auth/Audit/History/Recipe/AxisTravel/Report/Hardware code in a scratch project.
/// Dates are fixed in 2024 so history retention and the 30-day interrupt lookback stay stable.
/// Wall-clock assertions use <see cref="DateTime"/> / <see cref="DateTimeOffset.DateTime"/> so the
/// suite does not depend on the machine time zone.
/// </summary>
public class T31CompatibilityTests
{
    private const string AdminPassword = "T31-Admin-Pass";
    private const string LegacyPassword = "T31-Legacy-Pass";
    private const string EngineerPassword = "T31-Eng-Pass";
    private const string TestKeyHex = "A1B2C3D4E5F60718293A4B5C6D7E8F90112233445566778899AABBCCDDEEFF00";
    private const string OriginalInterruptedReason =
        "程序异常退出或断电，运行未正常结束（下次启动时补记，结束时间按最后的记录估算）";

    [Fact]
    public void Relative_paths_and_file_names_match_original_AppPaths()
    {
        using var paths = JsonDocument.Parse(File.ReadAllText(Path.Combine(GoldenRoot(), "original-apppaths.json")));
        var original = paths.RootElement;

        Assert.Equal(Norm(AppPaths.DataDirectory), original.GetProperty("Data").GetString());
        Assert.Equal(AppPaths.AccountsFile, original.GetProperty("Accounts").GetString());
        Assert.Equal(AppPaths.AccountsKeyFile, original.GetProperty("AccountsKey").GetString());
        Assert.Equal(AppPaths.SettingsFile, original.GetProperty("Settings").GetString());
        Assert.Equal(AppPaths.HardwareFile, original.GetProperty("HardwareConfigOverride").GetString());
        Assert.Equal(AppPaths.AxisTravelFile, original.GetProperty("AxisTravel").GetString());
        Assert.Equal(Norm(AppPaths.HistoryDirectory), original.GetProperty("History").GetString());
        Assert.Equal(AppPaths.HistoryFile(new DateOnly(2024, 6, 1)), original.GetProperty("HistoryFile").GetString());
        Assert.Equal(Norm(AppPaths.AccuracyDirectory), original.GetProperty("HistoryAccuracy").GetString());
        Assert.Equal(AppPaths.AccuracyFile("t31-run-complete"), original.GetProperty("AccuracyFile").GetString());
        Assert.Equal(Norm(AppPaths.AuditDirectory), original.GetProperty("AuditLog").GetString());
        Assert.Equal(AppPaths.AuditFile(new DateOnly(2024, 6, 1)), original.GetProperty("AuditFile").GetString());
        Assert.Equal("Data/Audit/yyyy-MM-dd.jsonl", AppPaths.AuditFilePattern);
        Assert.Equal(Norm(AppPaths.LogsDirectory), original.GetProperty("Logs").GetString());
        Assert.Equal(Norm(AppPaths.BurnInConfigDirectory), original.GetProperty("BurnInDir").GetString() + "/Config");
        Assert.Equal(AppPaths.BurnInConfigFile, original.GetProperty("BurnInConfigFile").GetString());
        Assert.Equal(Norm(AppPaths.ReportDirectory), original.GetProperty("Reports").GetString());
        Assert.Equal(AppPaths.ReportTemplateFile, original.GetProperty("ReportTemplate").GetString());
        Assert.Equal(AppPaths.DailyReportFile(new DateOnly(2024, 6, 1)), original.GetProperty("DailyReport").GetString());
        Assert.Equal("Burnin/Report/BurnInReport_yyyyMMdd.xlsx", AppPaths.DailyReportFilePattern);
        Assert.Equal(AppPaths.OperationLogExportFile("20240601_120000"), original.GetProperty("OperationLogExport").GetString());
        Assert.Equal("Burnin/Report/OperationLog_*.csv", AppPaths.OperationLogExportPattern);
        Assert.Equal(HardwareConfigLocation.DefaultDirectory, original.GetProperty("HardwareDefault").GetString());
        Assert.Equal("Burnin", original.GetProperty("BurnInDir").GetString());
    }

    [Fact]
    public async Task Signed_accounts_and_legacy_sha256_upgrade_on_login()
    {
        using var program = GoldenProgram.Copy();
        Assert.Equal(TestKeyHex, File.ReadAllText(Path.Combine(program.Path, "Data", "Auth", "accounts.key")).Trim());

        var auth = new AuthService(program.Path);
        var listed = await auth.ListAccountsAsync();
        Assert.Equal(3, listed.Count);
        Assert.Contains(listed, account => account.UserName == "t31-admin" && account.Role == UserRole.Admin);
        Assert.Contains(listed, account => account.UserName == "t31-legacy" && account.Role == UserRole.Operator);
        Assert.Contains(listed, account => account.UserName == "t31-engineer" && account.Role == UserRole.Engineer);

        var admin = await auth.LoginAsync("t31-admin", AdminPassword);
        Assert.True(admin.Success, admin.Message);
        await auth.LogoutAsync();

        var engineer = await auth.LoginAsync("t31-engineer", EngineerPassword);
        Assert.True(engineer.Success, engineer.Message);
        await auth.LogoutAsync();

        var before = File.ReadAllText(Path.Combine(program.Path, "Data", "Auth", "accounts.json"));
        Assert.Contains("E083E7EC0DB44969A1BAAB5D54EB267D1D14FB8875418F26ED327E21EB7070F0", before, StringComparison.OrdinalIgnoreCase);

        var wrong = await auth.LoginAsync("t31-legacy", "not-the-password");
        Assert.False(wrong.Success);
        Assert.Contains("E083E7EC0DB44969A1BAAB5D54EB267D1D14FB8875418F26ED327E21EB7070F0",
            File.ReadAllText(Path.Combine(program.Path, "Data", "Auth", "accounts.json")),
            StringComparison.OrdinalIgnoreCase);

        var upgraded = await auth.LoginAsync("t31-legacy", LegacyPassword);
        Assert.True(upgraded.Success, upgraded.Message);
        Assert.Equal(UserRole.Operator, upgraded.Account!.Role);

        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(program.Path, "Data", "Auth", "accounts.json")));
        var legacy = document.RootElement.EnumerateArray().Single(item => AccountName(item) == "t31-legacy");
        Assert.StartsWith("PBKDF2$", legacy.GetProperty("PasswordHash").GetString());
        Assert.False(string.IsNullOrWhiteSpace(legacy.GetProperty("Signature").GetString()));

        var again = await auth.LoginAsync("t31-legacy", LegacyPassword);
        Assert.True(again.Success, again.Message);
    }

    [Fact]
    public async Task Tampered_signed_account_cannot_login()
    {
        using var program = GoldenProgram.Copy();
        var path = Path.Combine(program.Path, "Data", "Auth", "accounts.json");
        var json = File.ReadAllText(path).Replace("\"Role\": \"Operator\"", "\"Role\": \"Admin\"", StringComparison.Ordinal);
        File.WriteAllText(path, json);

        var auth = new AuthService(program.Path);
        var result = await auth.LoginAsync("t31-legacy", LegacyPassword);
        Assert.False(result.Success);
        Assert.Contains("签名", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_reads_unchained_and_chained_lines_and_continues_the_chain()
    {
        using var program = GoldenProgram.Copy();
        var log = new OperationLog(program.Path);

        var unchained = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 1) });
        Assert.True(unchained.Integrity.Intact, unchained.Integrity.Message);
        Assert.Equal(2, unchained.Entries.Count);
        AssertAudit(unchained.Entries, new DateTime(2024, 6, 1, 8, 0, 0), "t31-admin", "账号", "登录", "合成账号登录", true);
        AssertAudit(unchained.Entries, new DateTime(2024, 6, 1, 8, 5, 0), "系统", "系统", "软件启动", null, true);

        var mixed = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 2) });
        Assert.True(mixed.Integrity.Intact, mixed.Integrity.Message);
        Assert.Equal(3, mixed.Entries.Count);
        AssertAudit(mixed.Entries, new DateTime(2024, 6, 2, 9, 0, 0), "t31-engineer", "老化配置", "保存配置", "旧无链行", true);
        AssertAudit(mixed.Entries, new DateTime(2024, 6, 2, 10, 0, 0), "系统", "系统", "软件启动", "带链记录", true);
        AssertAudit(mixed.Entries, new DateTime(2024, 6, 2, 10, 5, 0), "t31-admin", "账号", "登录", "合成账号", true);
        Assert.All(mixed.Entries.Where(entry => entry.Time.DateTime.Hour >= 10), entry => Assert.False(string.IsNullOrEmpty(entry.Chain)));

        var chained = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 3) });
        Assert.True(chained.Integrity.Intact, chained.Integrity.Message);
        Assert.Equal(2, chained.Entries.Count);
        AssertAudit(chained.Entries, new DateTime(2024, 6, 3, 11, 0, 0), "系统", "报表", "生成报表", "BurnInReport_20240601.xlsx", true);
        AssertAudit(chained.Entries, new DateTime(2024, 6, 3, 11, 5, 0), "t31-admin", "老化", "开始老化", null, true);
        Assert.All(chained.Entries, entry => Assert.False(string.IsNullOrEmpty(entry.Chain)));

        log.Record(new OperationLogWrite
        {
            Category = "系统",
            Action = "兼容写入",
            Detail = "T31",
            UserName = "t31-admin",
            Success = true,
            Time = new DateTimeOffset(2024, 6, 3, 18, 0, 0, TimeSpan.Zero),
        });
        await log.FlushAsync();

        var after = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 3) });
        Assert.True(after.Integrity.Intact, after.Integrity.Message);
        Assert.Equal(3, after.Entries.Count);
        var written = AssertAudit(after.Entries, new DateTime(2024, 6, 3, 18, 0, 0), "t31-admin", "系统", "兼容写入", "T31", true);
        Assert.False(string.IsNullOrEmpty(written.Prev));
        Assert.False(string.IsNullOrEmpty(written.Chain));
        Assert.Equal(chained.Entries.OrderBy(entry => entry.Time).Last().Chain, written.Prev);
    }

    [Fact]
    public async Task History_reads_day_files_accuracy_embedded_details_and_recovers_snapshots()
    {
        using var program = GoldenProgram.Copy();
        var clock = new FixedClock(new DateTimeOffset(2024, 6, 4, 12, 0, 0, TimeSpan.Zero));
        var history = new HistoryService(program.Path, clock);

        var rows = history.Query(new HistoryQuery());
        var complete = Assert.Single(rows, row => row.Id == "t31-run-complete");
        AssertHistory(
            complete,
            start: new DateTime(2024, 6, 1, 10, 0, 0),
            end: new DateTime(2024, 6, 1, 11, 30, 0),
            completedCycles: 10,
            success: true,
            finalState: StoredFinalState.Completed,
            failureReason: null,
            axisCycles: 10,
            cylinderActions: 4,
            doToggles: 2,
            diEvents: 1,
            cycleCount: 10,
            lastCycleSeconds: 12.5,
            avgCycleSeconds: 12,
            accuracyChecks: 1,
            eventTime: new DateTime(2024, 6, 1, 10, 0, 0),
            eventMessage: "开始");

        var overnight = Assert.Single(rows, row => row.Id == "t31-run-overnight");
        AssertHistory(
            overnight,
            start: new DateTime(2024, 6, 1, 23, 0, 0),
            end: new DateTime(2024, 6, 2, 1, 0, 0),
            completedCycles: 10,
            success: false,
            finalState: StoredFinalState.Stopped,
            failureReason: "用户停止",
            axisCycles: 10,
            cylinderActions: 4,
            doToggles: 2,
            diEvents: 1,
            cycleCount: 10,
            lastCycleSeconds: 12.5,
            avgCycleSeconds: 12,
            accuracyChecks: 1,
            eventTime: new DateTime(2024, 6, 1, 10, 0, 0),
            eventMessage: "开始");

        var embeddedRun = Assert.Single(rows, row => row.Id == "t31-run-embedded");
        AssertHistory(
            embeddedRun,
            start: new DateTime(2024, 5, 30, 8, 0, 0),
            end: new DateTime(2024, 5, 30, 9, 0, 0),
            completedCycles: 10,
            success: true,
            finalState: StoredFinalState.Completed,
            failureReason: null,
            axisCycles: 10,
            cylinderActions: 4,
            doToggles: 2,
            diEvents: 1,
            cycleCount: 10,
            lastCycleSeconds: 12.5,
            avgCycleSeconds: 12,
            accuracyChecks: 1,
            eventTime: new DateTime(2024, 6, 1, 10, 0, 0),
            eventMessage: "开始");

        var snapshot = Assert.Single(rows, row => row.Id == "t31-run-snapshot");
        Assert.Equal(new DateTime(2024, 6, 2, 22, 0, 0), snapshot.StartTime.DateTime);
        Assert.Null(snapshot.EndTime);
        Assert.Null(snapshot.FinalState);
        Assert.Equal("t31-admin", snapshot.Operator);
        Assert.Equal(RunMode.Cycle, snapshot.RunMode);
        Assert.Equal(0, snapshot.DurationHours);
        Assert.False(snapshot.DryRun);
        Assert.Equal(3, snapshot.CompletedCycles);
        Assert.Equal(10, snapshot.TotalCycles);
        Assert.False(snapshot.IsSuccess);
        Assert.Equal(3, snapshot.Stats.AxisCycles);
        Assert.Equal(1, snapshot.Stats.CylinderActions);
        Assert.Equal(0, snapshot.Stats.DoToggles);
        Assert.Equal(3, snapshot.Stats.CycleCount);
        Assert.Equal(11, snapshot.Stats.LastCycleSeconds);
        Assert.Equal(11, snapshot.Stats.AvgCycleSeconds);
        var snapshotEvent = Assert.Single(snapshot.Events);
        Assert.Equal(new DateTime(2024, 6, 2, 22, 10, 0), snapshotEvent.Time);
        Assert.Equal("Info", snapshotEvent.Level);
        Assert.Equal("运行中快照", snapshotEvent.Message);

        var accuracy = history.GetAccuracy("t31-run-complete");
        Assert.NotNull(accuracy);
        var sample = Assert.Single(accuracy);
        Assert.Equal(new DateTime(2024, 6, 1, 10, 20, 0), sample.Time);
        Assert.Equal(5, sample.Cycle);
        Assert.Equal(0, sample.AxisId);
        Assert.Equal("HolderX", sample.AxisName);
        Assert.Equal("Carrier", sample.AxisGroup);
        Assert.Equal("End", sample.Target);
        Assert.Equal(12.5, sample.TargetPos);
        Assert.Equal(12.48, sample.ActualPos);
        Assert.Equal(-0.02, sample.Deviation);
        Assert.True(sample.Pass);
        Assert.Equal("WorkSpeed", sample.SpeedName);
        Assert.Equal(20, sample.SpeedValue);
        Assert.Equal(0.1, sample.AccTime);
        Assert.Equal(0.1, sample.DecTime);
        Assert.Equal(AxisLoadStatus.NoLoad, sample.LoadStatus);

        var embedded = history.GetAccuracy("t31-run-embedded");
        Assert.NotNull(embedded);
        var embeddedSample = Assert.Single(embedded);
        Assert.Equal(new DateTime(2024, 5, 30, 8, 20, 0), embeddedSample.Time);
        Assert.Equal("HolderY", embeddedSample.AxisName);
        Assert.Equal("Start", embeddedSample.Target);
        Assert.Equal(AxisLoadStatus.Load, embeddedSample.LoadStatus);

        var recovered = await history.RecoverInterruptedAsync();
        var interrupted = Assert.Single(recovered);
        Assert.Equal("t31-run-snapshot", interrupted.Id);
        Assert.Equal(StoredFinalState.Interrupted, interrupted.FinalState);
        Assert.False(interrupted.IsSuccess);
        Assert.Equal(OriginalInterruptedReason, interrupted.FailureReason);
        Assert.Equal(OriginalInterruptedReason, StoredFinalState.InterruptedReason);
        Assert.NotNull(interrupted.EndTime);
        Assert.Equal(new DateTime(2024, 6, 2, 22, 10, 0), interrupted.EndTime.Value.DateTime);
        Assert.Equal(new DateTime(2024, 6, 2, 22, 0, 0), interrupted.StartTime.DateTime);
        Assert.Equal("t31-admin", interrupted.Operator);
        Assert.Equal(RunMode.Cycle, interrupted.RunMode);
        Assert.False(interrupted.DryRun);

        var after = history.Query(new HistoryQuery());
        var stored = after.Single(row => row.Id == "t31-run-snapshot");
        Assert.Equal(StoredFinalState.Interrupted, stored.FinalState);
        Assert.Equal(OriginalInterruptedReason, stored.FailureReason);
        Assert.Equal(new DateTime(2024, 6, 2, 22, 10, 0), stored.EndTime!.Value.DateTime);
        Assert.Equal("Completed", after.Single(row => row.Id == "t31-run-complete").FinalState);
        Assert.Equal(new DateTime(2024, 6, 2, 1, 0, 0), after.Single(row => row.Id == "t31-run-overnight").EndTime!.Value.DateTime);
    }

    [Fact]
    public async Task BurnIn_reads_comments_and_merge_save_keeps_file_only_and_unknown_fields()
    {
        using var program = GoldenProgram.Copy();
        var store = new BurnInConfigStore(() => AgingEngineState.Idle, program.Path);
        var loaded = store.Load();
        Assert.Equal(BurnInLoadStatus.Loaded, loaded.Status);
        AssertBurnIn(loaded.Config, repeatTimes: 2, accuracyTolerance: 0.5);

        loaded.Config.RepeatTimes = 9;
        loaded.Config.AccuracyTolerance = 0.2;
        var saved = await store.SaveAsync(loaded.Config);
        Assert.True(saved.Success, saved.Message);

        var again = store.Load();
        AssertBurnIn(again.Config, repeatTimes: 9, accuracyTolerance: 0.2);
    }

    [Fact]
    public async Task AxisTravel_reads_slash_comments_and_can_update_one_axis()
    {
        using var program = GoldenProgram.Copy();
        var text = File.ReadAllText(Path.Combine(program.Path, "Data", "AxisTravel.json"));
        Assert.Contains("//", text, StringComparison.Ordinal);

        var store = new AxisTravelStore(program.Path);
        var loaded = store.Load();
        Assert.Equal(2, loaded.Count);
        Assert.Equal(-1.5, loaded["HolderX"].Min);
        Assert.Equal(20.25, loaded["HolderX"].Max);
        Assert.Equal("自动寻限位", loaded["HolderX"].Source);
        Assert.Equal(15, loaded["HolderY"].Max);

        var saved = await store.SaveAxisAsync("HolderY", new AxisTravel { Min = 0.5, Max = 14, Source = "手工填写" });
        Assert.True(saved.Success, saved.Message);
        var again = store.Load();
        Assert.Equal(20.25, again["HolderX"].Max);
        Assert.Equal(0.5, again["HolderY"].Min);
        Assert.Equal(14, again["HolderY"].Max);
    }

    [Fact]
    public void Hardware_json_relative_directory_and_field_ConfigHardware_load()
    {
        using var program = GoldenProgram.Copy();
        var location = HardwareConfigLocation.Resolve(program.Path);
        Assert.True(location.IsValid, location.Error);
        Assert.Equal(Path.GetFullPath(Path.Combine(program.Path, "ConfigHardware")), location.Directory);

        var loaded = HardwareConfigReader.Load(location.Directory);
        Assert.True(loaded.Success, loaded.Error);
        var config = loaded.Config!;

        var hardwareDir = Path.Combine(GoldenRoot(), "ConfigHardware");
        using var mc = JsonDocument.Parse(File.ReadAllText(Path.Combine(hardwareDir, "MC.json")));
        var card = Values(mc.RootElement)[0];
        Assert.Contains("McBAC632E", config.ControllerType, StringComparison.Ordinal);
        Assert.Equal(card.GetProperty("Address").GetString(), config.Ip);
        Assert.Equal(card.GetProperty("CardNo").GetInt32(), config.CardNo);
        Assert.Equal(card.GetProperty("Baud").GetUInt32(), config.Baud);
        Assert.Equal(card.GetProperty("MaxAxis").GetInt32(), config.MaxAxis);
        Assert.Equal(card.GetProperty("MaxDi").GetInt32(), config.MaxDi);
        Assert.Equal(card.GetProperty("MaxDo").GetInt32(), config.MaxDo);
        Assert.Equal(Values(card.GetProperty("Equiv"))[0].GetDouble(), config.Equiv);
        Assert.True(config.AutoOpen);

        using var axesDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(hardwareDir, "Axis.Json")));
        var axisRows = Values(axesDoc.RootElement);
        Assert.Equal(axisRows.Count, config.Axes.Count);
        AssertAxis(config, axisRows, "HolderX");
        AssertAxis(config, axisRows, "HolderZ");

        using var speedDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(hardwareDir, "Speed.json")));
        AssertSpeed(config, Values(speedDoc.RootElement), "HomeSpeed");
        AssertSpeed(config, Values(speedDoc.RootElement), "WorkSpeed");

        using var diDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(hardwareDir, "DI.json")));
        var diRows = Values(diDoc.RootElement);
        Assert.Equal(diRows.Count, config.DigitalInputs.Count);
        AssertDi(config, diRows, "SafetyCircuitStatus");
        AssertDi(config, diRows, "StopButton");
        AssertDi(config, diRows, "EmergencyStopButton");
        AssertDi(config, diRows, "ResetButton");

        using var doDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(hardwareDir, "DO.json")));
        var doRows = Values(doDoc.RootElement);
        Assert.Equal(doRows.Count, config.DigitalOutputs.Count);
        AssertDo(config, doRows, "SafetyDoorShielding");
        AssertDo(config, doRows, "Buzzer");
        AssertDo(config, doRows, "TriColorGreenLight");

        using var machine = JsonDocument.Parse(File.ReadAllText(Path.Combine(hardwareDir, "MachineSetting.Json")));
        Assert.Equal(machine.RootElement.GetProperty("MachineId").GetString(), config.MachineId);
        Assert.Equal(machine.RootElement.GetProperty("MachineName").GetString(), config.MachineName);
        Assert.Equal(machine.RootElement.GetProperty("IsDoorEnable").GetBoolean(), config.IsDoorEnable);
        Assert.Equal(machine.RootElement.GetProperty("IsGratingEnable").GetBoolean(), config.IsGratingEnable);
        Assert.Equal(JsonSerializer.Deserialize<string>(File.ReadAllText(Path.Combine(hardwareDir, "MachineType.json"))), config.MachineType);

        using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(GoldenRoot(), "original-hardware-summary.json")));
        Assert.Equal(config.Axes.Count, summary.RootElement.GetProperty("AxisCount").GetInt32());
        Assert.Equal(config.MachineId, summary.RootElement.GetProperty("MachineId").GetString());
        Assert.Equal(config.DigitalInputs.Count, summary.RootElement.GetProperty("InputCount").GetInt32());
        Assert.Equal(config.DigitalOutputs.Count, summary.RootElement.GetProperty("OutputCount").GetInt32());
    }

    [Fact]
    public void Invalid_hardware_json_does_not_fall_back_to_the_default_machine_directory()
    {
        using var program = GoldenProgram.Copy();
        File.WriteAllText(Path.Combine(program.Path, "Data", "hardware.json"), "{ }");
        var location = HardwareConfigLocation.Resolve(program.Path);
        Assert.False(location.IsValid);
        Assert.False(string.IsNullOrEmpty(location.Error));
    }

    [Fact]
    public async Task Report_settings_template_path_and_daily_file_name_match_the_original()
    {
        using var program = GoldenProgram.Copy();
        var clock = new FixedClock(new DateTimeOffset(2024, 6, 4, 12, 0, 0, TimeSpan.Zero));
        var history = new HistoryService(program.Path, clock);
        var report = new BurnInReportService(program.Path, history, () => AgingEngineState.Idle, clock);

        Assert.Equal("合成线体/工站1", report.LineStation);

        var template = AppPaths.Combine(program.Path, AppPaths.ReportTemplateFile);
        Assert.True(File.Exists(template), template);
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(TestPaths.RepoRoot(), "src", "Modules", "Report", "Templates", "BurnInReportTemplate.xlsx")),
            File.ReadAllBytes(Path.Combine(GoldenRoot(), "Burnin", "Report", "BurnInReportTemplate.xlsx")));

        await report.GenerateAsync(new DateOnly(2024, 6, 1));
        var daily = AppPaths.Combine(program.Path, AppPaths.DailyReportFile(new DateOnly(2024, 6, 1)));
        Assert.True(File.Exists(daily), daily);
        Assert.Equal("BurnInReport_20240601.xlsx", Path.GetFileName(daily));
        using (var workbook = new XLWorkbook(daily))
        {
            var info = workbook.Worksheet("报表信息");
            var runs = workbook.Worksheet("联动老化运行记录");
            var accuracy = workbook.Worksheet("定位精度记录");
            Assert.Equal("T31-001", info.Cell("B4").GetString());
            Assert.Equal("合成机台", info.Cell("B5").GetString());
            Assert.Equal("合成线体/工站1", info.Cell("B6").GetString());
            Assert.Equal("EPIQC", info.Cell("B7").GetString());
            Assert.Equal(new DateTime(2024, 6, 1), info.Cell("B8").GetDateTime().Date);
            Assert.Equal(new DateTime(2024, 6, 1), info.Cell("B9").GetDateTime().Date);
            Assert.Equal(1, runs.Cell("A2").GetDouble());
            Assert.Equal(new DateTime(2024, 6, 1), runs.Cell("B2").GetDateTime().Date);
            Assert.Equal(10, runs.Cell("G2").GetDouble());
            Assert.Equal("正常", runs.Cell("L2").GetString());
            Assert.Equal("t31-admin", runs.Cell("M2").GetString());
            Assert.Equal("合成老化；循环模式，目标10轮；完成", runs.Cell("N2").GetString());
            Assert.Equal("HolderX", accuracy.Cell("G2").GetString());
            Assert.Equal("Carrier", accuracy.Cell("F2").GetString());
            Assert.Equal(12.5, accuracy.Cell("N2").GetDouble());
            Assert.Equal(12.48, accuracy.Cell("O2").GetDouble());
            Assert.Equal("Pass", accuracy.Cell("R2").GetString());
            Assert.Equal("空载", accuracy.Cell("L2").GetString());
        }

        await report.GenerateAsync(new DateOnly(2024, 6, 2));
        var overnightReport = AppPaths.Combine(program.Path, AppPaths.DailyReportFile(new DateOnly(2024, 6, 2)));
        Assert.True(File.Exists(overnightReport));
        using (var workbook = new XLWorkbook(overnightReport))
        {
            var runs = workbook.Worksheet("联动老化运行记录");
            Assert.Equal(new DateTime(2024, 6, 1), runs.Cell("B2").GetDateTime().Date);
            Assert.Equal(10, runs.Cell("G2").GetDouble());
            Assert.Equal("t31-admin", runs.Cell("M2").GetString());
            Assert.Equal("合成老化；循环模式，目标10轮；停止", runs.Cell("N2").GetString());
            Assert.Equal("正常", runs.Cell("L2").GetString());
        }

        var saved = await report.SaveLineStationAsync("合成线体/工站2");
        Assert.True(saved.Success, saved.Message);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(program.Path, "Data", "settings.json")));
        Assert.Equal("合成线体/工站2", settings.RootElement.GetProperty("LineStation").GetString());
        Assert.Equal("合成线体/工站2", report.LineStation);
    }

    private static OperationLogEntry AssertAudit(
        IReadOnlyList<OperationLogEntry> entries,
        DateTime time,
        string user,
        string category,
        string action,
        string? detail,
        bool success)
    {
        var entry = Assert.Single(entries, item => item.Action == action && item.Time.DateTime == time);
        Assert.Equal(time, entry.Time.DateTime);
        Assert.Equal(user, entry.User);
        Assert.Equal(category, entry.Category);
        Assert.Equal(action, entry.Action);
        Assert.Equal(detail, entry.Detail);
        Assert.Equal(success, entry.Success);
        return entry;
    }

    private static void AssertHistory(
        AgingSessionRecord row,
        DateTime start,
        DateTime end,
        int completedCycles,
        bool success,
        string finalState,
        string? failureReason,
        int axisCycles,
        int cylinderActions,
        int doToggles,
        int diEvents,
        int cycleCount,
        double lastCycleSeconds,
        double avgCycleSeconds,
        int accuracyChecks,
        DateTime eventTime,
        string eventMessage)
    {
        Assert.Equal(start, row.StartTime.DateTime);
        Assert.Equal(end, row.EndTime!.Value.DateTime);
        Assert.Equal("BurnIn", row.RecipeId);
        Assert.Equal("合成老化", row.RecipeName);
        Assert.Equal("EPIQC", row.MachineType);
        Assert.Equal("t31-admin", row.Operator);
        Assert.Equal("T31-001", row.MachineId);
        Assert.Equal("合成机台", row.MachineName);
        Assert.Equal(RunMode.Cycle, row.RunMode);
        Assert.Equal(0, row.DurationHours);
        Assert.False(row.DryRun);
        Assert.Equal(10, row.TotalCycles);
        Assert.Equal(completedCycles, row.CompletedCycles);
        Assert.Equal(success, row.IsSuccess);
        Assert.Equal(finalState, row.FinalState);
        Assert.Equal(failureReason, row.FailureReason);
        Assert.Equal(0.05, row.AccuracyTolerance);
        Assert.Equal(axisCycles, row.Stats.AxisCycles);
        Assert.Equal(cylinderActions, row.Stats.CylinderActions);
        Assert.Equal(doToggles, row.Stats.DoToggles);
        Assert.Equal(diEvents, row.Stats.DiEvents);
        Assert.Equal(0, row.Stats.AlarmCount);
        Assert.Equal(0, row.Stats.DiAssertFails);
        Assert.Equal(cycleCount, row.Stats.CycleCount);
        Assert.Equal(lastCycleSeconds, row.Stats.LastCycleSeconds);
        Assert.Equal(avgCycleSeconds, row.Stats.AvgCycleSeconds);
        Assert.Equal(accuracyChecks, row.Stats.AccuracyChecks);
        Assert.Equal(0, row.Stats.AccuracyFails);
        var runEvent = Assert.Single(row.Events);
        Assert.Equal(eventTime, runEvent.Time);
        Assert.Equal("Info", runEvent.Level);
        Assert.Equal(eventMessage, runEvent.Message);
        Assert.Empty(row.Faults);
    }

    private static void AssertBurnIn(BurnInConfig config, int repeatTimes, double accuracyTolerance)
    {
        Assert.Equal(repeatTimes, config.RepeatTimes);
        Assert.Equal(RunMode.Duration, config.RunMode);
        Assert.Equal(1.5, config.DurationHours);
        Assert.True(config.DryRun);
        Assert.Equal(3, config.MaxConsecutiveFailures);
        Assert.False(config.StopOnDiAssertFail);
        Assert.False(config.StopOnAxisAlarm);
        Assert.Equal(accuracyTolerance, config.AccuracyTolerance);
        Assert.Equal(10, config.AccuracySampleInterval);
        Assert.Null(config.EndStep);
        Assert.NotNull(config.ExtensionData);
        Assert.Equal("合成线体A", config.ExtensionData["StationNote"].GetString());
        Assert.Equal(3, config.ExtensionData["SchemaRevision"].GetInt32());

        var task = Assert.Single(config.Tasks);
        Assert.Equal("往复夹紧", task.TaskName);
        Assert.True(task.Enabled);
        AssertAxisConfig(Assert.Single(task.Axes), "HolderX", 0, 0, 12.5, 1.5, "Table", "水平", AxisLoadStatus.Load);
        AssertAxisConfig(Assert.Single(task.SafeAxes), "HolderZ", 2, 0, 0, 8, "", "", AxisLoadStatus.NoLoad);

        var cylinder = Assert.Single(task.Cylinders);
        Assert.Equal("Clamp", cylinder.CylinderName);
        Assert.True(cylinder.Enabled);
        Assert.Equal(500, cylinder.DelayMs);
        Assert.Equal("", cylinder.Remark);

        var di = Assert.Single(task.DiSignals);
        Assert.Equal("ClampSensor", di.DiName);
        Assert.True(di.Enabled);
        Assert.Equal(4, di.SampleSeconds);
        Assert.Equal(2, di.MinToggleCount);
        Assert.Equal(1, di.ExpectedLevel);
        Assert.Equal("", di.Remark);

        var dout = Assert.Single(task.DoSignals);
        Assert.Equal("Lamp", dout.DoName);
        Assert.True(dout.Enabled);
        Assert.Equal(250.5, dout.DelayMs);
        Assert.Equal("", dout.Remark);

        var group = Assert.Single(config.MutexGroups);
        Assert.Equal("Table", group.GroupName);
        AssertAxisConfig(Assert.Single(group.Axes), "HolderX", 0, 0, 12.5, 1.5, "Table", "水平", AxisLoadStatus.Load);
    }

    private static void AssertAxisConfig(
        BurnInAxis axis,
        string name,
        int index,
        double start,
        double end,
        double safe,
        string mutex,
        string remark,
        AxisLoadStatus load)
    {
        Assert.Equal("Carrier", axis.AxisGroup);
        Assert.Equal(index, axis.AxisIndex);
        Assert.Equal(name, axis.AxisName);
        Assert.Equal(start, axis.StartPos);
        Assert.Equal(end, axis.EndPos);
        Assert.Equal(safe, axis.SafePos);
        Assert.Equal("WorkSpeed", axis.SpeedName);
        Assert.Equal(mutex, axis.MutexGroup);
        Assert.True(axis.Enabled);
        Assert.Equal(remark, axis.Remark);
        Assert.Equal(load, axis.LoadStatus);
    }

    private static void AssertAxis(HardwareConfig config, IReadOnlyList<JsonElement> rows, string name)
    {
        var row = rows.Single(item => item.GetProperty("Name").GetString() == name);
        var axis = Assert.Single(config.Axes, item => item.Name == name);
        Assert.Equal(row.GetProperty("Channel").GetInt32(), axis.Channel);
        Assert.Equal(row.GetProperty("MaxVel").GetDouble(), axis.MaxVel);
        Assert.Equal(row.GetProperty("MotorType").GetInt32(), axis.MotorType);
        Assert.Equal(row.GetProperty("IsHasEncoder").GetBoolean(), axis.IsHasEncoder);
        Assert.Equal(row.GetProperty("EncoderAndPositionGap").GetDouble(), axis.EncoderAndPositionGap);
        Assert.Equal(row.GetProperty("SlaveId").GetInt32(), axis.SlaveId);
        Assert.Equal(row.GetProperty("Address").GetInt32(), axis.Address);
        Assert.Equal(row.GetProperty("SubIndex").GetInt32(), axis.SubIndex);
        var home = row.GetProperty("HomeProperty");
        Assert.Equal(home.GetProperty("HomeOrder").GetInt32(), axis.HomeOrder);
        Assert.Equal(home.GetProperty("Mode").GetInt32(), axis.HomeMode);
        Assert.Equal(home.GetProperty("MoveDir").GetInt32(), axis.HomeDirection);
        Assert.Equal(home.GetProperty("HomeOffset").GetDouble(), axis.HomeOffset);
        Assert.Equal(home.GetProperty("SpeedName").GetString(), axis.HomeSpeedName);
        Assert.Equal(AxisHomeKind.EtherCatServo, axis.HomeKind);
    }

    private static void AssertSpeed(HardwareConfig config, IReadOnlyList<JsonElement> rows, string name)
    {
        var row = rows.Single(item => item.GetProperty("Name").GetString() == name).GetProperty("Speed");
        var speed = Assert.Single(config.SpeedProfiles, item => item.Name == name);
        Assert.Equal(row.GetProperty("MoveVel").GetDouble(), speed.MoveVel);
        Assert.Equal(row.GetProperty("StartVel").GetDouble(), speed.StartVel);
        Assert.Equal(row.GetProperty("StopVel").GetDouble(), speed.StopVel);
        Assert.Equal(row.GetProperty("Acc").GetDouble(), speed.Acc);
        Assert.Equal(row.GetProperty("Dec").GetDouble(), speed.Dec);
    }

    private static void AssertDi(HardwareConfig config, IReadOnlyList<JsonElement> rows, string name)
    {
        var row = rows.Single(item => item.GetProperty("Name").GetString() == name);
        var input = Assert.Single(config.DigitalInputs, item => item.Name == name);
        Assert.Equal(row.GetProperty("Channel").GetInt32(), input.Channel);
        Assert.Equal(row.GetProperty("ValueNegation").GetBoolean(), input.ValueNegation);
        Assert.Equal((DiFuncType)row.GetProperty("DiFuncType").GetInt32(), input.Func);
    }

    private static void AssertDo(HardwareConfig config, IReadOnlyList<JsonElement> rows, string name)
    {
        var row = rows.Single(item => item.GetProperty("Name").GetString() == name);
        var output = Assert.Single(config.DigitalOutputs, item => item.Name == name);
        Assert.Equal(row.GetProperty("Channel").GetInt32(), output.Channel);
        Assert.Equal(row.GetProperty("ValueNegation").GetBoolean(), output.ValueNegation);
    }

    private static List<JsonElement> Values(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().Select(item => item.Clone()).ToList();
        }

        return element.GetProperty("$values").EnumerateArray().Select(item => item.Clone()).ToList();
    }

    private static string? AccountName(JsonElement item)
    {
        if (item.TryGetProperty("UserName", out var named))
        {
            return named.GetString();
        }

        if (item.TryGetProperty("Username", out var original))
        {
            return original.GetString();
        }

        return null;
    }

    private static string Norm(string path) => path.Replace('\\', '/').TrimEnd('/');

    private static string GoldenRoot()
    {
        var source = Path.Combine(TestPaths.RepoRoot(), "tests", "Unit", "Fixtures", "T31");
        if (Directory.Exists(source))
        {
            return source;
        }

        var copied = Path.Combine(AppContext.BaseDirectory, "Fixtures", "T31");
        if (Directory.Exists(copied))
        {
            return copied;
        }

        throw new DirectoryNotFoundException("找不到 T31 金样目录。");
    }

    private sealed class GoldenProgram : IDisposable
    {
        private GoldenProgram(string path) => Path = path;

        public string Path { get; }

        public static GoldenProgram Copy()
        {
            var dest = Directory.CreateTempSubdirectory("agingtool-t31-").FullName;
            CopyDirectory(GoldenRoot(), dest);
            return new GoldenProgram(dest);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(directory.Replace(source, dest, StringComparison.Ordinal));
            }

            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                File.Copy(file, file.Replace(source, dest, StringComparison.Ordinal), overwrite: true);
            }
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }
}
