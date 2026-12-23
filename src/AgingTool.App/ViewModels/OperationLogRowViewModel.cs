using AgingTool.Shared.Contracts.Audit;

namespace AgingTool.App.ViewModels;

/// <summary>One operation-log grid row. Failed rows bind <see cref="Success"/> so the view can mark them red.</summary>
public sealed class OperationLogRowViewModel
{
    public OperationLogRowViewModel(OperationLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        TimeText = entry.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        User = entry.User ?? "";
        Category = entry.Category ?? "";
        Action = entry.Action ?? "";
        Detail = entry.Detail ?? "";
        Success = entry.Success;
        ResultText = entry.Success ? "成功" : "失败";
    }

    public string TimeText { get; }

    public string User { get; }

    public string Category { get; }

    public string Action { get; }

    public string Detail { get; }

    public bool Success { get; }

    public string ResultText { get; }
}
