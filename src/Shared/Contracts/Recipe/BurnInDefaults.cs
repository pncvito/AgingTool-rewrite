namespace AgingTool.Shared.Contracts.Recipe;

/// <summary>SPEC §6.3 表中的默认值。</summary>
public static class BurnInDefaults
{
    public const int RepeatTimes = 1;

    public const int MaxConsecutiveFailures = 1;

    public const int AccuracySampleInterval = 10;

    public const double AccuracyTolerance = 0;

    public const double DurationHours = 0;

    public const string SpeedName = "WorkSpeed";

    public const int DelayMs = 500;

    public const double SampleSeconds = 4;
}
