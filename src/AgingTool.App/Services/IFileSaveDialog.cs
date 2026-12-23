namespace AgingTool.App.Services;

/// <summary>Injectable save-file picker so ViewModels can export without opening a real dialog in tests.</summary>
public interface IFileSaveDialog
{
    /// <summary>Returns the chosen path, or null when the user cancels.</summary>
    string? PickSavePath(string title, string defaultFileName, string filter);
}
