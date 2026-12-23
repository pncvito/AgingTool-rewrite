namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FixedClock : TimeProvider
{
    public FixedClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; set; }

    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}
