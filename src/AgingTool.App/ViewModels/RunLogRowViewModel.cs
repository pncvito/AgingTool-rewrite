using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.App.ViewModels;

/// <summary>One rolling run-log line. Time keeps milliseconds (SPEC FR-12).</summary>
public sealed class RunLogRowViewModel
{
    public RunLogRowViewModel(RunEvent entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        TimeText = entry.Time.ToString("HH:mm:ss.fff");
        Level = entry.Level ?? "";
        Message = entry.Message ?? "";
        IsError = string.Equals(Level, "Error", StringComparison.OrdinalIgnoreCase);
        IsWarning = string.Equals(Level, "Warning", StringComparison.OrdinalIgnoreCase);
    }

    public string TimeText { get; }

    public string Level { get; }

    public string Message { get; }

    public bool IsError { get; }

    public bool IsWarning { get; }
}
