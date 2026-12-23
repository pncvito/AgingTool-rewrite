using Microsoft.Win32;

namespace AgingTool.App.Services;

/// <summary>WPF <see cref="SaveFileDialog"/> adapter for history CSV export.</summary>
public sealed class WpfFileSaveDialog : IFileSaveDialog
{
    public string? PickSavePath(string title, string defaultFileName, string filter)
    {
        var dialog = new SaveFileDialog
        {
            Title = string.IsNullOrWhiteSpace(title) ? "保存" : title,
            FileName = defaultFileName ?? "",
            Filter = string.IsNullOrWhiteSpace(filter) ? "所有文件 (*.*)|*.*" : filter,
            AddExtension = true,
            OverwritePrompt = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
