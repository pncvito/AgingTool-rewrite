using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class AppPathsTests
{
    [Fact]
    public void Constants_match_spec_section_6_1()
    {
        Assert.Equal("Data/", AppPaths.DataDirectory);
        Assert.Equal("Data/Auth/accounts.json", AppPaths.AccountsFile);
        Assert.Equal("Data/Auth/accounts.key", AppPaths.AccountsKeyFile);
        Assert.Equal("Data/settings.json", AppPaths.SettingsFile);
        Assert.Equal("Data/hardware.json", AppPaths.HardwareFile);
        Assert.Equal("Data/AxisTravel.json", AppPaths.AxisTravelFile);
        Assert.Equal("Data/History/yyyy-MM-dd.json", AppPaths.HistoryFilePattern);
        Assert.Equal("Data/History/Accuracy/{RunId}.json", AppPaths.AccuracyFilePattern);
        Assert.Equal("Data/Audit/yyyy-MM-dd.jsonl", AppPaths.AuditFilePattern);
        Assert.Equal("Data/Logs/", AppPaths.LogsDirectory);
        Assert.Equal("Burnin/Config/BurnIn.json", AppPaths.BurnInConfigFile);
        Assert.Equal("Burnin/Report/BurnInReportTemplate.xlsx", AppPaths.ReportTemplateFile);
        Assert.Equal("Burnin/Report/BurnInReport_yyyyMMdd.xlsx", AppPaths.DailyReportFilePattern);
        Assert.Equal("Burnin/Report/OperationLog_*.csv", AppPaths.OperationLogExportPattern);
    }

    [Fact]
    public void Dated_and_named_files_fill_in_the_spec_patterns()
    {
        var day = new DateOnly(2026, 12, 15);

        Assert.Equal("Data/History/2026-12-15.json", AppPaths.HistoryFile(day));
        Assert.Equal("Data/History/Accuracy/run-1.json", AppPaths.AccuracyFile("run-1"));
        Assert.Equal("Data/Audit/2026-12-15.jsonl", AppPaths.AuditFile(day));
        Assert.Equal("Burnin/Report/BurnInReport_20261215.xlsx", AppPaths.DailyReportFile(day));
        Assert.Equal("Burnin/Report/OperationLog_20261215.csv", AppPaths.OperationLogExportFile("20261215"));
    }

    [Fact]
    public void Combine_places_a_spec_path_under_the_program_directory()
    {
        var program = Path.Combine(Path.GetTempPath(), "agingtool-paths");
        var full = AppPaths.Combine(program, AppPaths.AccountsFile);

        Assert.Equal(
            Path.GetFullPath(Path.Combine(program, "Data", "Auth", "accounts.json")),
            full);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"a\b")]
    [InlineData("a/b")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    public void AccuracyFile_rejects_a_path_or_windows_device_name(string runId)
    {
        Assert.Throws<ArgumentException>(() => AppPaths.AccuracyFile(runId));
    }
}
