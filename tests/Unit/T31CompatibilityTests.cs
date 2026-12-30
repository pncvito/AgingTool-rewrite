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

namespace AgingTool.Tests.Unit;

/// <summary>
/// SPEC §8.1 golden-file compatibility. Fixtures under Fixtures/T31 were produced by the
/// original Auth/Audit/History/Recipe/AxisTravel/Report/Hardware code in a scratch project.
/// Dates are fixed in 2024 so history retention and the 30-day interrupt lookback stay stable.
/// </summary>
public class T31CompatibilityTests
{
    private const string AdminPassword = "T31-Admin-Pass";
    private const string LegacyPassword = "T31-Legacy-Pass";
    private const string EngineerPassword = "T31-Eng-Pass";
    private const string TestKeyHex = "A1B2C3D4E5F60718293A4B5C6D7E8F90112233445566778899AABBCCDDEEFF00";

    [Fact]
    public void Relative_paths_and_file_names_match_original_AppPaths()
    {
        using var paths = JsonDocument.Parse(File.ReadAllText(Path.Combine(GoldenRoot(), "original-apppaths.json")));
        var original = paths.RootElement;

        Assert.Equal(AppPaths.AccountsFile, original.GetProperty("Accounts").GetString());
        Assert.Equal(AppPaths.AccountsKeyFile, original.GetProperty("AccountsKey").GetString());
        Assert.Equal(AppPaths.SettingsFile, original.GetProperty("Settings").GetString());
        Assert.Equal(AppPaths.HardwareFile, original.GetProperty("HardwareConfigOverride").GetString());
        Assert.Equal(AppPaths.AxisTravelFile, original.GetProperty("AxisTravel").GetString());
        Assert.Equal(AppPaths.HistoryFile(new DateOnly(2024, 6, 1)), original.GetProperty("HistoryFile").GetString());
        Assert.Equal(AppPaths.AccuracyFile("t31-run-complete"), original.GetProperty("AccuracyFile").GetString());
        Assert.Equal("Data/Audit/2024-06-01.jsonl", AppPaths.AuditFile(new DateOnly(2024, 6, 1)));
        Assert.Equal(AppPaths.BurnInConfigFile, original.GetProperty("BurnInConfigFile").GetString());
        Assert.Equal(AppPaths.ReportTemplateFile, original.GetProperty("ReportTemplate").GetString());
        Assert.Equal(AppPaths.DailyReportFile(new DateOnly(2024, 6, 1)), original.GetProperty("DailyReport").GetString());
        Assert.Equal(HardwareConfigLocation.DefaultDirectory, original.GetProperty("HardwareDefault").GetString());
        Assert.Equal("Burnin/Report/BurnInReport_yyyyMMdd.xlsx", AppPaths.DailyReportFilePattern);
    }

    [Fact]
    public async Task Signed_accounts_and_legacy_sha256_upgrade_on_login()
    {
        using var program = GoldenProgram.Copy();
        Assert.Equal(TestKeyHex, File.ReadAllText(Path.Combine(program.Path, "Data", "Auth", "accounts.key")).Trim());

        var auth = new AuthService(program.Path);
        var listed = auth.ListAccounts();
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
        Assert.Contains(unchained.Entries, entry => entry.Action == "登录" && entry.User == "t31-admin");

        var mixed = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 2) });
        Assert.True(mixed.Integrity.Intact, mixed.Integrity.Message);
        Assert.Equal(3, mixed.Entries.Count);
        Assert.Contains(mixed.Entries, entry => entry.Detail == "旧无链行");
        Assert.Contains(mixed.Entries, entry => !string.IsNullOrEmpty(entry.Chain));

        var chained = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 3) });
        Assert.True(chained.Integrity.Intact, chained.Integrity.Message);
        Assert.Equal(2, chained.Entries.Count);
        Assert.All(chained.Entries, entry => Assert.False(string.IsNullOrEmpty(entry.Chain)));

        log.Record(new OperationLogWrite
        {
            Category = "系统",
            Action = "兼容写入",
            Detail = "T31",
            UserName = "t31-admin",
            Time = new DateTimeOffset(2024, 6, 3, 18, 0, 0, TimeSpan.Zero),
        });
        await log.FlushAsync();

        var after = log.Query(new AuditQuery { Day = new DateOnly(2024, 6, 3) });
        Assert.True(after.Integrity.Intact, after.Integrity.Message);
        Assert.Equal(3, after.Entries.Count);
        var written = after.Entries.Single(entry => entry.Action == "兼容写入");
        Assert.False(string.IsNullOrEmpty(written.Prev));
        Assert.False(string.IsNullOrEmpty(written.Chain));
        Assert.Equal(chained.Entries.OrderBy(entry => entry.Time).Last().Chain, written.Prev);
    }

    [Fact]
    public async Task History_reads_day_files_accuracy_embedded_details_and_recovers_snapshots()
    {
        using var program = GoldenProgram.Copy();
        var clock = new FixedClock(new DateTimeOffset(2024, 6, 3, 8, 0, 0, TimeSpan.Zero));
        var history = new HistoryService(program.Path, clock);

        var rows = history.Query(new HistoryQuery());
        Assert.Contains(rows, row => row.Id == "t31-run-complete" && row.FinalState == "Completed" && row.IsSuccess);
        Assert.Contains(rows, row => row.Id == "t31-run-overnight" && row.EndTime is not null);
        Assert.Contains(rows, row => row.Id == "t31-run-embedded");
        var snapshot = Assert.Single(rows, row => row.Id == "t31-run-snapshot");
        Assert.Null(snapshot.EndTime);
        Assert.Null(snapshot.FinalState);
        Assert.Equal(3, snapshot.CompletedCycles);

        var accuracy = history.GetAccuracy("t31-run-complete");
        Assert.NotNull(accuracy);
        var sample = Assert.Single(accuracy);
        Assert.Equal("HolderX", sample.AxisName);
        Assert.Equal("End", sample.Target);
        Assert.Equal(AxisLoadStatus.NoLoad, sample.LoadStatus);

        var embedded = history.GetAccuracy("t31-run-embedded");
        Assert.NotNull(embedded);
        Assert.Equal("HolderY", Assert.Single(embedded).AxisName);

        var recovered = await history.RecoverInterruptedAsync();
        var interrupted = Assert.Single(recovered);
        Assert.Equal("t31-run-snapshot", interrupted.Id);
        Assert.Equal(StoredFinalState.Interrupted, interrupted.FinalState);
        Assert.False(interrupted.IsSuccess);
        Assert.Contains(StoredFinalState.InterruptedReason, interrupted.FailureReason);
        Assert.NotNull(interrupted.EndTime);

        var after = history.Query(new HistoryQuery());
        Assert.Equal(StoredFinalState.Interrupted, after.Single(row => row.Id == "t31-run-snapshot").FinalState);
        Assert.Equal("Completed", after.Single(row => row.Id == "t31-run-complete").FinalState);
    }

    [Fact]
    public async Task BurnIn_reads_comments_and_merge_save_keeps_file_only_and_unknown_fields()
    {
        using var program = GoldenProgram.Copy();
        var store = new BurnInConfigStore(() => AgingEngineState.Idle, program.Path);
        var loaded = store.Load();
        Assert.Equal(BurnInLoadStatus.Loaded, loaded.Status);
        Assert.Equal(2, loaded.Config.RepeatTimes);
        Assert.Equal(RunMode.Duration, loaded.Config.RunMode);
        Assert.True(loaded.Config.DryRun);
        Assert.Equal(3, loaded.Config.MaxConsecutiveFailures);
        Assert.False(loaded.Config.StopOnDiAssertFail);
        Assert.False(loaded.Config.StopOnAxisAlarm);
        Assert.Single(loaded.Config.MutexGroups);
        Assert.Equal("往复夹紧", Assert.Single(loaded.Config.Tasks).TaskName);
        Assert.NotNull(loaded.Config.ExtensionData);
        Assert.Equal("合成线体A", loaded.Config.ExtensionData["StationNote"].GetString());
        Assert.Equal(3, loaded.Config.ExtensionData["SchemaRevision"].GetInt32());

        loaded.Config.RepeatTimes = 9;
        loaded.Config.AccuracyTolerance = 0.2;
        var saved = await store.SaveAsync(loaded.Config);
        Assert.True(saved.Success, saved.Message);

        var again = store.Load();
        Assert.Equal(9, again.Config.RepeatTimes);
        Assert.Equal(0.2, again.Config.AccuracyTolerance);
        Assert.True(again.Config.DryRun);
        Assert.Equal(3, again.Config.MaxConsecutiveFailures);
        Assert.False(again.Config.StopOnDiAssertFail);
        Assert.Single(again.Config.MutexGroups);
        Assert.Equal("合成线体A", again.Config.ExtensionData!["StationNote"].GetString());
        Assert.Equal(3, again.Config.ExtensionData["SchemaRevision"].GetInt32());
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
        Assert.Contains("McBAC632E", config.ControllerType, StringComparison.Ordinal);
        Assert.Equal("192.168.5.11", config.Ip);
        Assert.Equal(0, config.CardNo);
        Assert.Equal("1045-001", config.MachineId);
        Assert.Equal("EPIQC", config.MachineName);
        Assert.Equal("EyepieceIQC", config.MachineType);
        Assert.Equal(15, config.Axes.Count);
        Assert.Contains(config.Axes, axis => axis.Name == "HolderX");
        Assert.Contains(config.DigitalInputs, input => input.Name == "SafetyCircuitStatus");
        Assert.True(config.SpeedProfiles.Count > 0);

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
        var history = new HistoryService(program.Path, new FixedClock(new DateTimeOffset(2024, 6, 3, 8, 0, 0, TimeSpan.Zero)));
        var report = new BurnInReportService(program.Path, history, () => AgingEngineState.Idle, TimeProvider.System);

        Assert.Equal("合成线体/工站1", report.LineStation);
        var saved = await report.SaveLineStationAsync("合成线体/工站2");
        Assert.True(saved.Success, saved.Message);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(program.Path, "Data", "settings.json")));
        Assert.Equal("合成线体/工站2", settings.RootElement.GetProperty("LineStation").GetString());

        var template = AppPaths.Combine(program.Path, AppPaths.ReportTemplateFile);
        Assert.True(File.Exists(template), template);
        Assert.Equal(
            File.ReadAllBytes(Path.Combine(TestPaths.RepoRoot(), "src", "Modules", "Report", "Templates", "BurnInReportTemplate.xlsx")),
            File.ReadAllBytes(Path.Combine(GoldenRoot(), "Burnin", "Report", "BurnInReportTemplate.xlsx")));

        await report.GenerateAsync(new DateOnly(2024, 6, 1));
        var daily = AppPaths.Combine(program.Path, AppPaths.DailyReportFile(new DateOnly(2024, 6, 1)));
        Assert.True(File.Exists(daily), daily);
        Assert.Equal("BurnInReport_20240601.xlsx", Path.GetFileName(daily));

        await report.GenerateAsync(new DateOnly(2024, 6, 2));
        Assert.True(File.Exists(AppPaths.Combine(program.Path, AppPaths.DailyReportFile(new DateOnly(2024, 6, 2)))));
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

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
