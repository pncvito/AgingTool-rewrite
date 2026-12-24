using AgingTool.App.Navigation;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Services;

/// <summary>
/// Startup shows the login window first. Successful login shows the main window.
/// Switch user and idle lock sign out, clear <c>ContentRegion</c>, and return to login.
/// Idle lock leaves aging running (SPEC FR-07). Exit and switch user stop aging after
/// confirmation when a run is in progress (SPEC FR-14).
/// </summary>
public sealed class SessionCoordinator : ISessionCoordinator
{
    private readonly IAuthService _auth;
    private readonly IContentNavigator _navigator;
    private readonly IRegionNavigator _regions;
    private readonly IDialogs _dialogs;
    private readonly IShellWindows _windows;
    private readonly IExitProtection _exitProtection;
    private readonly IdleLock _idleLock;
    private bool _shellLoaded;
    private bool _busy;

    public SessionCoordinator(
        IAuthService auth,
        IContentNavigator navigator,
        IRegionNavigator regions,
        IDialogs dialogs,
        IShellWindows windows,
        IIdleTimeSource idleTime,
        IVisibleDialogProbe visibleDialogs,
        IExitProtection exitProtection,
        TimeProvider? clock = null,
        Action<Action>? dispatch = null)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        _regions = regions ?? throw new ArgumentNullException(nameof(regions));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
        _exitProtection = exitProtection ?? throw new ArgumentNullException(nameof(exitProtection));
        _windows.MainWindowClosed += OnMainWindowClosed;
        _idleLock = new IdleLock(
            auth,
            dialogs,
            idleTime ?? throw new ArgumentNullException(nameof(idleTime)),
            visibleDialogs ?? throw new ArgumentNullException(nameof(visibleDialogs)),
            LockDueToIdleAsync,
            clock,
            dispatch);
    }

    public IdleLock IdleLock => _idleLock;

    public bool CanEnterMainWindow => _auth.Current is not null && _windows.IsMainVisible;

    public bool ExitApproved { get; private set; }

    public void Start()
    {
        _windows.HideMain();
        _windows.ShowLogin();
    }

    public async Task CompleteLoginAsync(LoginResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Success || _auth.Current is null)
        {
            return;
        }

        _windows.HideLogin();
        _windows.ShowMain();
        EnsureShellLoaded();
        _navigator.NavigateToDefault();
        _idleLock.Start();

        if (result.UsesDefaultPassword)
        {
            var reminder = string.IsNullOrWhiteSpace(result.Message)
                ? LoginCopy.DefaultPasswordReminder
                : result.Message;
            _dialogs.Inform(reminder);
        }

        var notice = _auth.AccountFileNotice;
        if (!string.IsNullOrWhiteSpace(notice))
        {
            _dialogs.Inform(notice);
        }

        await Task.CompletedTask.ConfigureAwait(true);
    }

    public async Task SwitchUserAsync()
    {
        if (_busy || _auth.Current is null)
        {
            return;
        }

        if (_exitProtection.IsAgingInProgress)
        {
            if (!await _exitProtection.ConfirmAndStopForSwitchUserAsync().ConfigureAwait(true))
            {
                return;
            }
        }
        else if (!_dialogs.Confirm(LoginCopy.SwitchUserConfirm))
        {
            return;
        }

        await ReturnToLoginAsync().ConfigureAwait(true);
    }

    public Task LockDueToIdleAsync() => ReturnToLoginAsync();

    public void CancelLogin()
    {
        _idleLock.Stop();
        try
        {
            if (_auth.Current is not null)
            {
                _ = _auth.LogoutAsync();
            }
        }
        finally
        {
            // The login window is already closed when the user dismisses it.
            // Do not call Close() again; always shut down so the mutex is released.
            _windows.Shutdown();
        }
    }

    public bool CanCloseImmediately() => ExitApproved || !_exitProtection.NeedsStopBeforeExit;

    public async Task<bool> RequestExitAsync()
    {
        if (ExitApproved)
        {
            ShutdownShell();
            return true;
        }

        if (_busy)
        {
            return false;
        }

        _busy = true;
        try
        {
            if (!await _exitProtection.ConfirmAndStopForExitAsync().ConfigureAwait(true))
            {
                return false;
            }

            ExitApproved = true;
            if (_windows.IsMainVisible)
            {
                // Closed handler shuts the process down (T19: no zombie mutex).
                _windows.CloseMain();
            }
            else
            {
                ShutdownShell();
            }

            return true;
        }
        finally
        {
            _busy = false;
        }
    }

    public void StopIdleLock() => _idleLock.Stop();

    public void NotifyMainWindowClosed() => OnMainWindowClosed();

    private void OnMainWindowClosed()
    {
        // Switch-user hides MainWindow; only an actual close should end the process.
        ShutdownShell();
    }

    private void ShutdownShell()
    {
        _idleLock.Stop();
        _windows.CloseLogin();
        _windows.Shutdown();
    }

    private async Task ReturnToLoginAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            _idleLock.Stop();
            if (_auth.Current is not null)
            {
                await _auth.LogoutAsync().ConfigureAwait(true);
            }

            _navigator.Clear();
            _windows.HideMain();
            _windows.ShowLogin();
        }
        finally
        {
            _busy = false;
        }
    }

    private void EnsureShellLoaded()
    {
        if (_shellLoaded)
        {
            return;
        }

        ShellRegionLoader.LoadSidebars(_regions);
        _shellLoaded = true;
    }
}
