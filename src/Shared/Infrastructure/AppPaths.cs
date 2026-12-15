namespace AgingTool.Shared.Infrastructure;

/// <summary>
/// Paths relative to the program directory. Strings match SPEC section 6.1.
/// SPEC 6.5 paths are not read: a root <c>Burnin.json</c>, <c>Data/Recipes/</c>, and <c>Data/Auth/settings.json</c>.
/// </summary>
public static class AppPaths
{
    public const string DataDirectory = "Data/";
    public const string AuthDirectory = "Data/Auth/";
    public const string AccountsFile = "Data/Auth/accounts.json";
    public const string AccountsKeyFile = "Data/Auth/accounts.key";
    public const string SettingsFile = "Data/settings.json";
    public const string HardwareFile = "Data/hardware.json";
    public const string AxisTravelFile = "Data/AxisTravel.json";
    public const string HistoryDirectory = "Data/History/";
    public const string HistoryFilePattern = "Data/History/yyyy-MM-dd.json";
    public const string AccuracyDirectory = "Data/History/Accuracy/";
    public const string AccuracyFilePattern = "Data/History/Accuracy/{RunId}.json";
    public const string AuditDirectory = "Data/Audit/";
    public const string AuditFilePattern = "Data/Audit/yyyy-MM-dd.jsonl";
    public const string LogsDirectory = "Data/Logs/";
    public const string BurnInConfigDirectory = "Burnin/Config/";
    public const string BurnInConfigFile = "Burnin/Config/BurnIn.json";
    public const string ReportDirectory = "Burnin/Report/";
    public const string ReportTemplateFile = "Burnin/Report/BurnInReportTemplate.xlsx";
    public const string DailyReportFilePattern = "Burnin/Report/BurnInReport_yyyyMMdd.xlsx";
    public const string OperationLogExportPattern = "Burnin/Report/OperationLog_*.csv";

    public static string HistoryFile(DateOnly day) =>
        $"{HistoryDirectory}{day:yyyy-MM-dd}.json";

    public static string AccuracyFile(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        if (!IsSingleFileName(runId))
        {
            throw new ArgumentException("RunId 必须是单个文件名。", nameof(runId));
        }

        return $"{AccuracyDirectory}{runId}.json";
    }

    public static string AuditFile(DateOnly day) =>
        $"{AuditDirectory}{day:yyyy-MM-dd}.jsonl";

    public static string DailyReportFile(DateOnly day) =>
        $"{ReportDirectory}BurnInReport_{day:yyyyMMdd}.xlsx";

    public static string OperationLogExportFile(string suffix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suffix);
        if (!IsSingleFileName(suffix))
        {
            throw new ArgumentException("导出文件名后缀无效。", nameof(suffix));
        }

        return $"{ReportDirectory}OperationLog_{suffix}.csv";
    }

    /// <summary>
    /// Places a SPEC-relative path under <paramref name="programDirectory"/>.
    /// </summary>
    public static string Combine(string programDirectory, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        string[] parts = [programDirectory, ..segments];
        return Path.GetFullPath(Path.Combine(parts));
    }

    private static bool IsSingleFileName(string name)
    {
        if (name is "." or "..")
        {
            return false;
        }

        if (name.Contains('/') || name.Contains('\\'))
        {
            return false;
        }

        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }
}
