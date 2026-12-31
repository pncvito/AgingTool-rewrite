using System.Collections.ObjectModel;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Auth;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 账号管理页。所有登录用户可改自己的密码；管理员可查看列表并添加、删除、重置他人密码
/// （SPEC FR-08、§5.8、AC-08.1）。
/// </summary>
public sealed class AccountManagementViewModel : BindableBase, INavigationAware, IDisposable
{
    public const string PasswordMismatchMessage = "两次输入的新密码不一致。";

    public const string CurrentPasswordRequiredMessage = "请输入当前密码。";

    public const string NewPasswordRequiredMessage = "请输入新密码。";

    public const string ConfirmPasswordRequiredMessage = "请再次输入新密码。";

    public const string UserNameRequiredMessage = "用户名不能为空。";

    public const string InitialPasswordRequiredMessage = "密码不能为空。";

    public const string ResetPasswordRequiredMessage = "请输入重置后的新密码。";

    public const string SelectAccountMessage = "请先选择一个账号。";

    public const string AdminRequiredMessage = "需要管理员权限。";

    private readonly IAuthService _auth;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly Action<Action> _dispatch;
    private readonly Action _currentChangedHandler;
    private bool _listening;
    private bool _disposed;
    private int _reloadGeneration;
    private string _currentPassword = "";
    private string _newPassword = "";
    private string _confirmNewPassword = "";
    private string _passwordErrorText = "";
    private string _newUserName = "";
    private string _newUserPassword = "";
    private string _resetPassword = "";
    private string _adminErrorText = "";
    private RoleOption _selectedRoleOption;
    private AccountRowViewModel? _selectedAccount;
    private bool _canManageAccounts;
    private bool _busy;

    public AccountManagementViewModel(IAuthService auth, IDialogs dialogs, IToastService toasts)
        : this(auth, dialogs, toasts, dispatch: null)
    {
    }

    internal AccountManagementViewModel(
        IAuthService auth,
        IDialogs dialogs,
        IToastService toasts,
        Action<Action>? dispatch)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _dispatch = dispatch ?? (action => action());

        RoleOptions =
        [
            new RoleOption(UserRole.Operator),
            new RoleOption(UserRole.Engineer),
            new RoleOption(UserRole.Admin),
        ];
        _selectedRoleOption = RoleOptions[0];

        ChangePasswordCommand = new DelegateCommand(ExecuteChangePassword, CanRun);
        AddUserCommand = new DelegateCommand(ExecuteAddUser, CanManage);
        DeleteUserCommand = new DelegateCommand(ExecuteDeleteUser, CanManageSelected);
        ResetPasswordCommand = new DelegateCommand(ExecuteResetPassword, CanManageSelected);
        RefreshCommand = new DelegateCommand(RefreshAccounts, CanManage);

        _currentChangedHandler = OnCurrentChanged;
        _ = RefreshFromAuthAsync();
    }

    public string Title { get; } = "账号管理";

    public IReadOnlyList<RoleOption> RoleOptions { get; }

    public ObservableCollection<AccountRowViewModel> Accounts { get; } = [];

    public DelegateCommand ChangePasswordCommand { get; }

    public DelegateCommand AddUserCommand { get; }

    public DelegateCommand DeleteUserCommand { get; }

    public DelegateCommand ResetPasswordCommand { get; }

    public DelegateCommand RefreshCommand { get; }

    public bool IsActive { get; private set; }

    public bool CanManageAccounts
    {
        get => _canManageAccounts;
        private set
        {
            if (SetProperty(ref _canManageAccounts, value))
            {
                RaiseBusy();
            }
        }
    }

    public string CurrentPassword
    {
        get => _currentPassword;
        set => SetProperty(ref _currentPassword, value ?? "");
    }

    public string NewPassword
    {
        get => _newPassword;
        set => SetProperty(ref _newPassword, value ?? "");
    }

    public string ConfirmNewPassword
    {
        get => _confirmNewPassword;
        set => SetProperty(ref _confirmNewPassword, value ?? "");
    }

    public string PasswordErrorText
    {
        get => _passwordErrorText;
        private set => SetProperty(ref _passwordErrorText, value);
    }

    public string NewUserName
    {
        get => _newUserName;
        set => SetProperty(ref _newUserName, value ?? "");
    }

    public string NewUserPassword
    {
        get => _newUserPassword;
        set => SetProperty(ref _newUserPassword, value ?? "");
    }

    public RoleOption SelectedRoleOption
    {
        get => _selectedRoleOption;
        set => SetProperty(ref _selectedRoleOption, value ?? RoleOptions[0]);
    }

    public AccountRowViewModel? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (SetProperty(ref _selectedAccount, value))
            {
                RaiseBusy();
            }
        }
    }

    public string ResetPassword
    {
        get => _resetPassword;
        set => SetProperty(ref _resetPassword, value ?? "");
    }

    public string AdminErrorText
    {
        get => _adminErrorText;
        private set => SetProperty(ref _adminErrorText, value);
    }

    public bool HasAccounts => Accounts.Count > 0;

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        StartListening();
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        ClearSensitiveInputs();
        _ = RefreshFromAuthAsync();
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
        StopListening();
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
        ClearSensitiveInputs();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StopListening();
        Interlocked.Increment(ref _reloadGeneration);
        _disposed = true;
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    public async Task ChangePasswordAsync()
    {
        if (_busy)
        {
            return;
        }

        if (_auth.Current is null)
        {
            ShowPasswordError("请先登录。");
            return;
        }

        PasswordErrorText = "";
        if (string.IsNullOrEmpty(CurrentPassword))
        {
            ShowPasswordError(CurrentPasswordRequiredMessage);
            return;
        }

        if (string.IsNullOrEmpty(NewPassword))
        {
            ShowPasswordError(NewPasswordRequiredMessage);
            return;
        }

        if (string.IsNullOrEmpty(ConfirmNewPassword))
        {
            ShowPasswordError(ConfirmPasswordRequiredMessage);
            return;
        }

        if (!string.Equals(NewPassword, ConfirmNewPassword, StringComparison.Ordinal))
        {
            ShowPasswordError(PasswordMismatchMessage);
            return;
        }

        _busy = true;
        RaiseBusy();
        try
        {
            var result = await _auth.ChangeOwnPasswordAsync(CurrentPassword, NewPassword).ConfigureAwait(true);
            if (!result.Success)
            {
                ShowPasswordError(string.IsNullOrWhiteSpace(result.Message) ? "修改密码失败。" : result.Message);
                return;
            }

            ClearOwnPasswordInputs();
            var message = string.IsNullOrWhiteSpace(result.Message) ? "密码已修改。" : result.Message;
            _toasts.Show(message, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowPasswordError("修改密码失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RaiseBusy();
        }
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    public async Task AddUserAsync()
    {
        if (!EnsureAdmin())
        {
            return;
        }

        if (_busy)
        {
            return;
        }

        AdminErrorText = "";
        var userName = NewUserName.Trim();
        if (userName.Length == 0)
        {
            ShowAdminError(UserNameRequiredMessage);
            return;
        }

        if (string.IsNullOrEmpty(NewUserPassword))
        {
            ShowAdminError(InitialPasswordRequiredMessage);
            return;
        }

        _busy = true;
        RaiseBusy();
        try
        {
            var result = await _auth.AddAccountAsync(userName, NewUserPassword, SelectedRoleOption.Role)
                .ConfigureAwait(true);
            if (!result.Success)
            {
                ShowAdminError(string.IsNullOrWhiteSpace(result.Message) ? "添加账号失败。" : result.Message);
                return;
            }

            NewUserName = "";
            NewUserPassword = "";
            SelectedRoleOption = RoleOptions[0];
            await ReloadAccountsAsync(Interlocked.Increment(ref _reloadGeneration)).ConfigureAwait(true);
            var message = string.IsNullOrWhiteSpace(result.Message) ? "账号已添加。" : result.Message;
            _toasts.Show(message, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowAdminError("添加账号失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RaiseBusy();
        }
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    public async Task DeleteUserAsync()
    {
        if (!EnsureAdmin())
        {
            return;
        }

        if (_busy)
        {
            return;
        }

        AdminErrorText = "";
        if (SelectedAccount is null)
        {
            ShowAdminError(SelectAccountMessage);
            return;
        }

        var target = SelectedAccount;
        if (!CanDelete(target, out var blocked))
        {
            ShowAdminError(blocked);
            return;
        }

        if (!_dialogs.Confirm("确定删除账号 " + target.UserName + "？"))
        {
            return;
        }

        _busy = true;
        RaiseBusy();
        try
        {
            var result = await _auth.DeleteAccountAsync(target.UserName).ConfigureAwait(true);
            if (!result.Success)
            {
                ShowAdminError(string.IsNullOrWhiteSpace(result.Message) ? "删除账号失败。" : result.Message);
                await ReloadAccountsAsync(Interlocked.Increment(ref _reloadGeneration)).ConfigureAwait(true);
                return;
            }

            await ReloadAccountsAsync(Interlocked.Increment(ref _reloadGeneration)).ConfigureAwait(true);
            var message = string.IsNullOrWhiteSpace(result.Message) ? "账号已删除。" : result.Message;
            _toasts.Show(message, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowAdminError("删除账号失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RaiseBusy();
        }
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    public async Task ResetPasswordAsync()
    {
        if (!EnsureAdmin())
        {
            return;
        }

        if (_busy)
        {
            return;
        }

        AdminErrorText = "";
        if (SelectedAccount is null)
        {
            ShowAdminError(SelectAccountMessage);
            return;
        }

        if (string.IsNullOrEmpty(ResetPassword))
        {
            ShowAdminError(ResetPasswordRequiredMessage);
            return;
        }

        var target = SelectedAccount;
        if (IsCurrentUser(target.UserName))
        {
            ShowAdminError("不能重置当前登录用户的密码，请修改自己的密码。");
            return;
        }

        if (!_dialogs.Confirm("确定重置账号 " + target.UserName + " 的密码？"))
        {
            return;
        }

        _busy = true;
        RaiseBusy();
        try
        {
            var result = await _auth.ResetPasswordAsync(target.UserName, ResetPassword).ConfigureAwait(true);
            if (!result.Success)
            {
                ShowAdminError(string.IsNullOrWhiteSpace(result.Message) ? "重置密码失败。" : result.Message);
                return;
            }

            ResetPassword = "";
            var message = string.IsNullOrWhiteSpace(result.Message) ? "密码已重置。" : result.Message;
            _toasts.Show(message, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowAdminError("重置密码失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RaiseBusy();
        }
    }

    public void RefreshAccounts()
    {
        _ = RefreshFromAuthAsync();
    }

    internal Task RefreshAccountsAsync() => RefreshFromAuthAsync();

    internal bool CanDelete(AccountRowViewModel account, out string message)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (IsCurrentUser(account.UserName))
        {
            message = "不能删除当前登录用户。";
            return false;
        }

        if (string.Equals(account.UserName, AuthConstants.BuiltInAdmin, StringComparison.OrdinalIgnoreCase))
        {
            message = "不能删除内置管理员。";
            return false;
        }

        if (account.Role == UserRole.Admin && Accounts.Count(row => row.Role == UserRole.Admin) <= 1)
        {
            message = "必须保留至少一名管理员。";
            return false;
        }

        message = "";
        return true;
    }

    private void ExecuteChangePassword() => _ = ChangePasswordAsync();

    private void ExecuteAddUser() => _ = AddUserAsync();

    private void ExecuteDeleteUser() => _ = DeleteUserAsync();

    private void ExecuteResetPassword() => _ = ResetPasswordAsync();

    private void OnCurrentChanged() => _dispatch(() => _ = RefreshFromAuthAsync());

    private void StartListening()
    {
        if (_listening)
        {
            return;
        }

        _auth.CurrentChanged += _currentChangedHandler;
        _listening = true;
    }

    private void StopListening()
    {
        if (!_listening)
        {
            return;
        }

        _auth.CurrentChanged -= _currentChangedHandler;
        _listening = false;
    }

    private async Task RefreshFromAuthAsync()
    {
        var generation = Interlocked.Increment(ref _reloadGeneration);
        CanManageAccounts = HasManagePermission();
        if (CanManageAccounts)
        {
            await ReloadAccountsAsync(generation).ConfigureAwait(true);
        }
        else
        {
            Accounts.Clear();
            SelectedAccount = null;
            AdminErrorText = "";
            RaisePropertyChanged(nameof(HasAccounts));
        }
    }

    private async Task ReloadAccountsAsync(int generation)
    {
        try
        {
            var selectedName = SelectedAccount?.UserName;
            var accounts = await _auth.ListAccountsAsync().ConfigureAwait(true);
            if (!CanApplyReload(generation))
            {
                return;
            }

            Accounts.Clear();
            foreach (var account in accounts)
            {
                Accounts.Add(new AccountRowViewModel(account));
            }

            SelectedAccount = selectedName is null
                ? null
                : Accounts.FirstOrDefault(row =>
                    string.Equals(row.UserName, selectedName, StringComparison.OrdinalIgnoreCase));
            RaisePropertyChanged(nameof(HasAccounts));
        }
        catch (Exception ex)
        {
            if (!CanApplyReload(generation))
            {
                return;
            }

            Accounts.Clear();
            SelectedAccount = null;
            RaisePropertyChanged(nameof(HasAccounts));
            ShowAdminError("读取账号列表失败：" + ex.Message);
        }
    }

    private bool CanApplyReload(int generation) =>
        !_disposed
        && generation == Volatile.Read(ref _reloadGeneration)
        && HasManagePermission();

    private bool HasManagePermission() =>
        _auth.Current?.Role == UserRole.Admin
        && _auth.HasPermission(Permission.ManageAccounts);

    private bool EnsureAdmin()
    {
        if (HasManagePermission())
        {
            CanManageAccounts = true;
            return true;
        }

        CanManageAccounts = false;
        ShowAdminError(AdminRequiredMessage);
        return false;
    }

    private bool CanManage() => !_busy && HasManagePermission();

    private bool CanManageSelected() => CanManage() && SelectedAccount is not null;

    private bool CanRun() => !_busy && _auth.Current is not null;

    private bool IsCurrentUser(string userName) =>
        _auth.Current is not null
        && string.Equals(_auth.Current.UserName, userName, StringComparison.OrdinalIgnoreCase);

    private void ClearOwnPasswordInputs()
    {
        CurrentPassword = "";
        NewPassword = "";
        ConfirmNewPassword = "";
        PasswordErrorText = "";
    }

    private void ClearSensitiveInputs()
    {
        ClearOwnPasswordInputs();
        NewUserPassword = "";
        ResetPassword = "";
    }

    /// <summary>
    /// AuthService raises <see cref="IAuthService.CurrentChanged"/> after
    /// <c>ConfigureAwait(false)</c>, so bound collections must be updated on the UI thread.
    /// The handler starts an async reload and does not need the UI update to finish before returning.
    /// </summary>
    internal static void DispatchToUi(Action action) => UiDispatch.BeginInvoke(action);

    private void ShowPasswordError(string message)
    {
        PasswordErrorText = message;
        _toasts.Show(message, ToastKind.Error);
    }

    private void ShowAdminError(string message)
    {
        AdminErrorText = message;
        _dialogs.Inform(message);
    }

    private void RaiseBusy()
    {
        ChangePasswordCommand.RaiseCanExecuteChanged();
        AddUserCommand.RaiseCanExecuteChanged();
        DeleteUserCommand.RaiseCanExecuteChanged();
        ResetPasswordCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
    }
}
