using System.Windows;
using AgingTool.App.Dialogs;

namespace AgingTool.App.Services;

/// <summary>WPF presenter for App-layer dialogs. Confirmation defaults to No.</summary>
public sealed class WpfConfirmPresenter : IConfirmPresenter
{
    public bool ShowConfirm(string title, string message)
    {
        var dialog = new ConfirmDialog(title, message)
        {
            Owner = Application.Current?.MainWindow,
        };
        dialog.ShowDialog();
        return dialog.Confirmed;
    }

    public void ShowInform(string title, string message)
    {
        var dialog = new InformDialog(title, message)
        {
            Owner = Application.Current?.MainWindow,
        };
        dialog.ShowDialog();
    }
}
