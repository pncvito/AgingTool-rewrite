using System.Windows;
using AgingTool.App.Views;

namespace AgingTool.App.Services;

/// <summary>Treats any visible window other than the shell and login window as a dialog.</summary>
public sealed class WpfVisibleDialogProbe : IVisibleDialogProbe
{
    public bool HasVisibleDialog()
    {
        var app = Application.Current;
        if (app is null)
        {
            return false;
        }

        if (!app.Dispatcher.CheckAccess())
        {
            return app.Dispatcher.Invoke(HasVisibleDialog);
        }

        foreach (Window window in app.Windows)
        {
            if (!window.IsVisible)
            {
                continue;
            }

            if (window is MainWindow or LoginWindow)
            {
                continue;
            }

            return true;
        }

        return false;
    }
}
