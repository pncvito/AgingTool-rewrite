using System.Windows;
using AgingTool.App.Dialogs;

namespace AgingTool.App.Services;

/// <summary>WPF presenter for App-layer dialogs. Confirmation defaults to No.</summary>
public sealed class WpfConfirmPresenter : IConfirmPresenter
{
    public bool ShowConfirm(string title, string message)
    {
        var dialog = new ConfirmDialog(title, message);
        ApplyOwner(dialog);
        dialog.ShowDialog();
        return dialog.Confirmed;
    }

    public void ShowInform(string title, string message)
    {
        var dialog = new InformDialog(title, message);
        ApplyOwner(dialog);
        dialog.ShowDialog();
    }

    /// <summary>
    /// Assigns an owner only when a window is actually visible. Login runs before
    /// <see cref="Application.MainWindow"/> is shown, and WPF rejects a hidden owner.
    /// </summary>
    internal static void ApplyOwner(Window dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);

        var owner = ResolveOwner(dialog);
        if (owner is not null)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            return;
        }

        dialog.Owner = null;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    internal static Window? ResolveOwner(Window dialog)
    {
        var app = Application.Current;
        if (app is null)
        {
            return null;
        }

        var main = app.MainWindow;
        if (IsUsableOwner(main, dialog))
        {
            return main;
        }

        foreach (Window window in app.Windows)
        {
            if (IsUsableOwner(window, dialog))
            {
                return window;
            }
        }

        return null;
    }

    private static bool IsUsableOwner(Window? window, Window dialog) =>
        window is not null
        && !ReferenceEquals(window, dialog)
        && window.IsVisible
        && window.IsLoaded;
}
