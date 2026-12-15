namespace AgingTool.Shared.Contracts.Aging;

/// <summary>老化与历史里由 SPEC 定死的时间。</summary>
public static class AgingLimits
{
    public const int MoveTimeoutSeconds = 120;

    public const int HomeTimeoutSeconds = 120;

    public const int CylinderResetTimeoutSeconds = 5;

    public static readonly TimeSpan HomePollInterval = TimeSpan.FromMilliseconds(50);

    public static readonly TimeSpan HistorySnapshotInterval = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan AccuracyRetention = TimeSpan.FromDays(365);

    public static readonly TimeSpan InterruptedLookback = TimeSpan.FromDays(30);

    public const int HistoryDefaultQueryDays = 30;

    /// <summary>历史页最多显示这么多条；导出不截断。</summary>
    public const int HistoryUiLimit = 200;

    /// <summary>运行日志界面保留行数。</summary>
    public const int RunLogUiLimit = 1000;

    /// <summary>报表定位精度页当天最多写入的行数。</summary>
    public const int ReportAccuracyRowLimit = 100_000;
}
