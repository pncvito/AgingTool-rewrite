namespace AgingTool.Shared.Contracts.Safety;

/// <summary>安全扫描节拍，与 SPEC §7.1 一致。</summary>
public static class SafetyLimits
{
    public static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(20);

    /// <summary>急停以外的信号需连续这么多次一致才生效。</summary>
    public const int DebounceCount = 3;

    /// <summary>约每秒做一次通讯检查（50 × 20ms）。</summary>
    public const int LinkCheckEveryScans = 50;

    public const int SafetyReadFailureLimit = 5;

    /// <summary>连续成功这么多次才清除安全输入读取失败告警。</summary>
    public const int SafetyReadRecoveryCount = 5;

    /// <summary>三色灯状态不变时重写输出的间隔。</summary>
    public static readonly TimeSpan TowerRewriteInterval = TimeSpan.FromSeconds(5);

    /// <summary>全轴急停失败后，信号仍保持时的重试次数（与原版 SafetyMonitor 一致）。</summary>
    public const int EmergencyStopRetryCount = 2;
}
