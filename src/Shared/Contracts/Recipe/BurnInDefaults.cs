namespace AgingTool.Shared.Contracts.Recipe;

/// <summary>SPEC §6.3 表中的默认值。气缸和 DO 的 <c>DelayMs</c> 是小数。</summary>
public static class BurnInDefaults
{
    public const int RepeatTimes = 1;

    public const int MaxConsecutiveFailures = 1;

    public const int AccuracySampleInterval = 10;

    public const double AccuracyTolerance = 0;

    public const double DurationHours = 0;

    public const string SpeedName = "WorkSpeed";

    public const double DelayMs = 500;

    public const double SampleSeconds = 4;

    /// <summary>不判断 DI 电平。</summary>
    public const int ExpectedLevel = -1;
}
