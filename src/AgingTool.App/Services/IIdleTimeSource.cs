namespace AgingTool.App.Services;

/// <summary>Last keyboard/mouse input idle duration. Production uses GetLastInputInfo.</summary>
public interface IIdleTimeSource
{
    TimeSpan GetIdleTime();
}
