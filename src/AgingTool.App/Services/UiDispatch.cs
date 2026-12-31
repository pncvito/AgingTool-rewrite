using System.Windows;
using System.Windows.Threading;

namespace AgingTool.App.Services;

/// <summary>
/// Shared WPF dispatcher helper. Background callbacks use <see cref="BeginInvoke"/> so the
/// caller is never blocked. Use <see cref="Invoke"/> only when later code on the calling
/// thread must observe the UI update.
/// </summary>
public static class UiDispatch
{
    public static void BeginInvoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!OperatingSystem.IsWindows())
        {
            action();
            return;
        }

        Dispatch(action, synchronous: false);
    }

    public static void Invoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!OperatingSystem.IsWindows())
        {
            action();
            return;
        }

        Dispatch(action, synchronous: true);
    }

    private static void Dispatch(Action action, bool synchronous)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            if (synchronous)
            {
                dispatcher.Invoke(action);
            }
            else
            {
                dispatcher.BeginInvoke(action);
            }
        }
        catch (Exception)
        {
            // Dispatcher may already be shutting down.
        }
    }
}
