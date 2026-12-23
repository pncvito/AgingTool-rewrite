using System.Windows;
using AgingTool.App.ViewModels;
using AgingTool.App.Views;
using AgingTool.Shared.Contracts.Auth;
using Prism.Ioc;

namespace AgingTool.App.Services;

/// <summary>Production window host. MainWindow stays hidden until login succeeds (AC-01.1).</summary>
public sealed class WpfShellWindows : IShellWindows
{
    private readonly IContainerProvider _container;
    private LoginWindow? _login;
    private bool _loginAccepted;

    public WpfShellWindows(IContainerProvider container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
    }

    public bool IsMainVisible => Main is { IsVisible: true };

    public bool IsLoginVisible => _login is { IsVisible: true };

    public void ShowLogin()
    {
        _loginAccepted = false;
        var login = EnsureLogin();
        login.ResetInputs();
        login.Show();
        login.Activate();
        if (Application.Current is not null)
        {
            Application.Current.MainWindow = login;
        }
    }

    public void HideLogin()
    {
        _loginAccepted = true;
        _login?.Hide();
    }

    public void ShowMain()
    {
        var main = Main ?? throw new InvalidOperationException("主窗口尚未创建。");
        main.ShowInTaskbar = true;
        main.Visibility = Visibility.Visible;
        main.Show();
        main.Activate();
        if (Application.Current is not null)
        {
            Application.Current.MainWindow = main;
        }
    }

    public void HideMain()
    {
        var main = Main;
        if (main is null)
        {
            return;
        }

        main.ShowInTaskbar = false;
        if (main.IsVisible)
        {
            main.Hide();
        }
        else
        {
            main.Visibility = Visibility.Hidden;
        }
    }

    public void Shutdown() => Application.Current?.Shutdown();

    private LoginWindow EnsureLogin()
    {
        if (_login is not null)
        {
            return _login;
        }

        var viewModel = _container.Resolve<LoginWindowViewModel>();
        viewModel.LoginSucceeded += result => _ = OnLoginSucceededAsync(result);
        var login = new LoginWindow();
        login.AttachViewModel(viewModel);
        login.Closed += OnLoginClosed;
        _login = login;
        return login;
    }

    private async Task OnLoginSucceededAsync(LoginResult result)
    {
        try
        {
            await _container.Resolve<ISessionCoordinator>().CompleteLoginAsync(result).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _container.Resolve<IDialogs>().Inform(LoginCopy.LoginFailedPrefix + ex.Message);
        }
    }

    private void OnLoginClosed(object? sender, EventArgs e)
    {
        if (_loginAccepted)
        {
            return;
        }

        _container.Resolve<ISessionCoordinator>().CancelLogin();
    }

    private static MainWindow? Main =>
        Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault()
        ?? Application.Current?.MainWindow as MainWindow;
}
