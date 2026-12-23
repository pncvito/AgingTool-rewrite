using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Auth;
using Prism.Commands;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

public sealed class LoginWindowViewModel : BindableBase
{
    private readonly IAuthService _auth;
    private readonly TimeProvider _clock;
    private string _userName = "";
    private string _password = "";
    private string _errorText = "";
    private bool _busy;
    private DateTimeOffset? _lockoutUntil;
    private CancellationTokenSource? _loginCts;
    private bool _cancelled;

    public LoginWindowViewModel(IAuthService auth, TimeProvider? clock = null)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _clock = clock ?? TimeProvider.System;
        LoginCommand = new DelegateCommand(ExecuteLogin, CanLogin);
        MaintenanceLoginCommand = new DelegateCommand(ExecuteMaintenanceLogin, CanMaintain);
    }

    public event Action<LoginResult>? LoginSucceeded;

    public DelegateCommand LoginCommand { get; }

    public DelegateCommand MaintenanceLoginCommand { get; }

    public string UserName
    {
        get => _userName;
        set
        {
            if (SetProperty(ref _userName, value ?? ""))
            {
                LoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value ?? ""))
            {
                LoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    public bool IsBusy
    {
        get => _busy;
        private set
        {
            if (SetProperty(ref _busy, value))
            {
                LoginCommand.RaiseCanExecuteChanged();
                MaintenanceLoginCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public void Reset()
    {
        CancelPendingLogin();
        _cancelled = false;
        UserName = "";
        Password = "";
        ErrorText = "";
        _lockoutUntil = null;
        IsBusy = false;
    }

    /// <summary>Stops an in-flight login when the login window is closed.</summary>
    public void CancelPendingLogin()
    {
        _cancelled = true;
        try
        {
            _loginCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The login call already finished and disposed the token source.
        }
    }

    /// <summary>Updates the lockout countdown. The login window calls this once a second.</summary>
    public void Tick()
    {
        if (_lockoutUntil is not DateTimeOffset until)
        {
            return;
        }

        var remaining = until - _clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            _lockoutUntil = null;
            ErrorText = "";
            LoginCommand.RaiseCanExecuteChanged();
            return;
        }

        ErrorText = LoginCopy.LockoutCountdown((int)Math.Ceiling(remaining.TotalSeconds));
        LoginCommand.RaiseCanExecuteChanged();
    }

    private bool CanLogin() => !_busy && _lockoutUntil is null;

    private bool CanMaintain() => !_busy;

    private void ExecuteLogin() => _ = LoginAsync();

    private void ExecuteMaintenanceLogin() => _ = MaintenanceLoginAsync();

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    internal async Task LoginAsync()
    {
        if (!CanLogin())
        {
            return;
        }

        IsBusy = true;
        var cts = ReplaceLoginCts();
        try
        {
            var result = await _auth.LoginAsync(UserName.Trim(), Password, cts.Token).ConfigureAwait(true);
            if (_cancelled || cts.IsCancellationRequested)
            {
                await AbandonCommittedLoginAsync(result).ConfigureAwait(true);
                return;
            }

            ApplyResult(result);
        }
        catch (OperationCanceledException)
        {
            await AbandonCommittedLoginAsync(result: null).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (!_cancelled)
            {
                ErrorText = LoginCopy.LoginFailedPrefix + ex.Message;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Ctrl+Shift+Alt+F8. Always enabled, including during a failed-login lockout (FR-06).</summary>
    internal async Task MaintenanceLoginAsync()
    {
        if (!CanMaintain())
        {
            return;
        }

        IsBusy = true;
        var cts = ReplaceLoginCts();
        try
        {
            var result = await _auth.LoginWithoutPasswordAsync(cts.Token).ConfigureAwait(true);
            if (_cancelled || cts.IsCancellationRequested)
            {
                await AbandonCommittedLoginAsync(result).ConfigureAwait(true);
                return;
            }

            ApplyResult(result);
        }
        catch (OperationCanceledException)
        {
            await AbandonCommittedLoginAsync(result: null).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (!_cancelled)
            {
                ErrorText = LoginCopy.LoginFailedPrefix + ex.Message;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task AbandonCommittedLoginAsync(LoginResult? result)
    {
        if (result?.Success == true || _auth.Current is not null)
        {
            await _auth.LogoutAsync().ConfigureAwait(true);
        }
    }

    private CancellationTokenSource ReplaceLoginCts()
    {
        _cancelled = false;
        _loginCts?.Dispose();
        _loginCts = new CancellationTokenSource();
        return _loginCts;
    }

    private void ApplyResult(LoginResult result)
    {
        if (result.Success)
        {
            ErrorText = "";
            _lockoutUntil = null;
            Password = "";
            LoginSucceeded?.Invoke(result);
            return;
        }

        ErrorText = result.Message;
        if (result.Message.Contains("锁定", StringComparison.Ordinal))
        {
            _lockoutUntil = _clock.GetUtcNow().Add(AuthConstants.LoginLockout);
            Tick();
        }
    }
}
