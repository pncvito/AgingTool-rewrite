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
    private LoginWindowViewModel? _loginViewModel;
    private bool _loginAccepted;
    private bool _hidingMain;
    private bool _mainCloseHooked;
    private bool _loginClosed;
    private bool _exitCloseInProgress;

    public WpfShellWindows(IContainerProvider container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
    }

    public bool IsMainVisible => Main is { IsVisible: true };

    public bool IsLoginVisible => _login is { IsVisible: true };

    public event Action? MainWindowClosed;

    public void ShowLogin()
    {
        _loginAccepted = false;
        _loginClosed = false;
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

    public void CloseLogin()
    {
        _loginAccepted = true;
        if (_loginClosed || _login is null)
        {
            _login = null;
            _loginViewModel = null;
            return;
        }

        var login = _login;
        _login = null;
        _loginViewModel = null;
        _loginClosed = true;
        login.Closing -= OnLoginClosing;
        login.Closed -= OnLoginClosed;
        login.Close();
    }

    public void ShowMain()
    {
        var main = Main ?? throw new InvalidOperationException("主窗口尚未创建。");
        HookMainClosed(main);
        main.ShowInTaskbar = true;
        main.Visibility = Visibility.Visible;
        main.Show();
        main.Activate();
        if (Application.Current is not null)
        {
            Application.Current.MainWindow = main;
        }
    }

    public void CloseMain()
    {
        var main = Main;
        if (main is null)
        {
            return;
        }

        HookMainClosed(main);
        main.Close();
    }

    public void HideMain()
    {
        var main = Main;
        if (main is null)
        {
            return;
        }

        HookMainClosed(main);
        _hidingMain = true;
        try
        {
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
        finally
        {
            _hidingMain = false;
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
        login.Closing += OnLoginClosing;
        login.Closed += OnLoginClosed;
        _loginViewModel = viewModel;
        _login = login;
        return login;
    }

    private async Task OnLoginSucceededAsync(LoginResult result)
    {
        if (_loginClosed)
        {
            var auth = _container.Resolve<IAuthService>();
            if (auth.Current is not null)
            {
                _ = auth.LogoutAsync();
            }

            return;
        }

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
        _loginClosed = true;
        _login = null;
        var viewModel = _loginViewModel;
        _loginViewModel = null;
        viewModel?.CancelPendingLogin();
        if (_loginAccepted)
        {
            return;
        }

        _container.Resolve<ISessionCoordinator>().CancelLogin();
    }

    private void HookMainClosed(MainWindow main)
    {
        if (_mainCloseHooked)
        {
            return;
        }

        main.Closing += OnMainClosing;
        main.Closed += OnMainClosed;
        _mainCloseHooked = true;
    }

    private void OnMainClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var session = _container.Resolve<ISessionCoordinator>();
        if (!ShellClosePolicy.ShouldCancelClose(
                _hidingMain,
                session.ExitApproved,
                _exitCloseInProgress,
                session.CanCloseImmediately()))
        {
            return;
        }

        e.Cancel = true;
        if (!_exitCloseInProgress)
        {
            _ = ConfirmThenCloseAsync(session);
        }
    }

    private void OnLoginClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        ISessionCoordinator session;
        try
        {
            session = _container.Resolve<ISessionCoordinator>();
        }
        catch (Exception)
        {
            return;
        }

        if (!ShellClosePolicy.ShouldCancelClose(
                _loginAccepted,
                session.ExitApproved,
                _exitCloseInProgress,
                session.CanCloseImmediately()))
        {
            return;
        }

        e.Cancel = true;
        if (!_exitCloseInProgress)
        {
            _ = ConfirmThenCloseAsync(session);
        }
    }

    private async Task ConfirmThenCloseAsync(ISessionCoordinator session)
    {
        if (_exitCloseInProgress)
        {
            return;
        }

        _exitCloseInProgress = true;
        try
        {
            await session.RequestExitAsync().ConfigureAwait(true);
        }
        finally
        {
            _exitCloseInProgress = false;
        }
    }

    private void OnMainClosed(object? sender, EventArgs e)
    {
        if (_hidingMain)
        {
            return;
        }

        CloseLogin();
        MainWindowClosed?.Invoke();
    }

    private static MainWindow? Main =>
        Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault()
        ?? Application.Current?.MainWindow as MainWindow;
}
