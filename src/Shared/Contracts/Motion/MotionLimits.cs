namespace AgingTool.Shared.Contracts.Motion;

/// <summary>板卡与手动调试的限值，数值来自 SPEC FR-25、FR-26、FR-28。</summary>
public static class MotionLimits
{
    public const int LinkFailLimit = 3;

    public const int StatusReadFailureLimit = 5;

    public const int HomeTimeoutSeconds = 120;

    public const int MoveTimeoutSeconds = 120;

    public const int CylinderTimeoutSeconds = 5;

    public const double DoorOpenSpeedRatio = 0.1;

    /// <summary>点动松开后，首次停下失败再重试的次数，之后全轴急停。</summary>
    public const int JogStopRetryCount = 2;

    public static readonly TimeSpan DebugPollInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>运行监控页坐标刷新间隔，与原版 500 ms 一致（SPEC §8.4）。</summary>
    public static readonly TimeSpan MonitorCoordinateRefreshInterval = TimeSpan.FromMilliseconds(500);
}
