using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeAuthService : IAuthService
{
    private readonly Dictionary<string, (string Password, UserRole Role)> _accounts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [AuthConstants.BuiltInAdmin] = (AuthConstants.DefaultAdminPassword, UserRole.Admin),
        };

    public AccountInfo? Current { get; set; }

    public string? AccountFileNotice { get; set; }

    public event Action? CurrentChanged;

    public bool HasPermission(Permission permission) =>
        Current is not null && RolePermissions.Grants(Current.Role, permission);

    public void SignIn(string userName, UserRole role)
    {
        Current = new AccountInfo { UserName = userName, Role = role };
        CurrentChanged?.Invoke();
    }

    public void AddUser(string userName, string password, UserRole role) =>
        _accounts[userName] = (password, role);

    public TaskCompletionSource? LoginGate { get; set; }

    public async Task<LoginResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        if (LoginGate is not null)
        {
            // Allow the login to commit even if the window closed, so tests can
            // verify a late success is logged out instead of left signed in.
            await LoginGate.Task.ConfigureAwait(false);
        }
        if (!_accounts.TryGetValue(userName ?? "", out var account) || account.Password != password)
        {
            return LoginResult.Failed("用户名或密码错误。");
        }

        var usesDefault = string.Equals(userName, AuthConstants.BuiltInAdmin, StringComparison.OrdinalIgnoreCase)
            && password == AuthConstants.DefaultAdminPassword;
        Current = new AccountInfo { UserName = userName!, Role = account.Role };
        CurrentChanged?.Invoke();
        var message = usesDefault ? "当前仍是初始密码，请尽快修改。" : "";
        var result = LoginResult.Succeeded(Current, usesDefault, message);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    public Task<LoginResult> LoginWithoutPasswordAsync(CancellationToken cancellationToken = default)
    {
        Current = new AccountInfo { UserName = AuthConstants.BuiltInAdmin, Role = UserRole.Admin };
        CurrentChanged?.Invoke();
        var usesDefault = _accounts[AuthConstants.BuiltInAdmin].Password == AuthConstants.DefaultAdminPassword;
        return Task.FromResult(LoginResult.Succeeded(Current, usesDefault));
    }

    public Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        Current = null;
        CurrentChanged?.Invoke();
        return Task.CompletedTask;
    }

    public TaskCompletionSource? ListAccountsHold { get; set; }

    public TaskCompletionSource? ListAccountsEntered { get; set; }

    public IReadOnlyList<AccountInfo> ListAccounts() =>
        _accounts.Select(pair => new AccountInfo { UserName = pair.Key, Role = pair.Value.Role }).ToArray();

    public async Task<IReadOnlyList<AccountInfo>> ListAccountsAsync(CancellationToken cancellationToken = default)
    {
        ListAccountsEntered?.TrySetResult();
        if (ListAccountsHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return ListAccounts();
    }

    public Task<OperationResult> ChangeOwnPasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (Current is null)
        {
            return Task.FromResult(OperationResult.Fail("请先登录。"));
        }

        if (string.IsNullOrEmpty(newPassword))
        {
            return Task.FromResult(OperationResult.Fail("密码不能为空。"));
        }

        if (!_accounts.TryGetValue(Current.UserName, out var account) || account.Password != oldPassword)
        {
            return Task.FromResult(OperationResult.Fail("原密码不正确。"));
        }

        _accounts[Current.UserName] = (newPassword, account.Role);
        return Task.FromResult(OperationResult.Ok("密码已修改。"));
    }

    public Task<OperationResult> AddAccountAsync(
        string userName,
        string password,
        UserRole role,
        CancellationToken cancellationToken = default)
    {
        if (!HasPermission(Permission.ManageAccounts))
        {
            return Task.FromResult(OperationResult.Fail("需要管理员权限。"));
        }

        if (!Enum.IsDefined(role))
        {
            return Task.FromResult(OperationResult.Fail("角色无效。"));
        }

        var name = userName?.Trim() ?? "";
        if (name.Length == 0)
        {
            return Task.FromResult(OperationResult.Fail("用户名不能为空。"));
        }

        if (name.Length > AuthConstants.MaxUserNameLength)
        {
            return Task.FromResult(OperationResult.Fail("用户名不能超过 32 个字符。"));
        }

        if (string.IsNullOrEmpty(password))
        {
            return Task.FromResult(OperationResult.Fail("密码不能为空。"));
        }

        if (_accounts.ContainsKey(name))
        {
            return Task.FromResult(OperationResult.Fail("用户名已存在。"));
        }

        _accounts[name] = (password, role);
        return Task.FromResult(OperationResult.Ok("账号已添加。"));
    }

    public Task<OperationResult> DeleteAccountAsync(string userName, CancellationToken cancellationToken = default)
    {
        if (!HasPermission(Permission.ManageAccounts))
        {
            return Task.FromResult(OperationResult.Fail("需要管理员权限。"));
        }

        var name = userName?.Trim() ?? "";
        if (name.Length == 0)
        {
            return Task.FromResult(OperationResult.Fail("用户名不能为空。"));
        }

        if (!_accounts.TryGetValue(name, out var account))
        {
            return Task.FromResult(OperationResult.Fail("账号不存在。"));
        }

        var storedName = _accounts.Keys.First(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
        if (Current is not null && string.Equals(storedName, Current.UserName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(OperationResult.Fail("不能删除当前登录用户。"));
        }

        if (string.Equals(storedName, AuthConstants.BuiltInAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(OperationResult.Fail("不能删除内置管理员。"));
        }

        if (account.Role == UserRole.Admin
            && _accounts.Count(pair => pair.Value.Role == UserRole.Admin
                && !string.Equals(pair.Key, storedName, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            return Task.FromResult(OperationResult.Fail("必须保留至少一名管理员。"));
        }

        _accounts.Remove(storedName);
        return Task.FromResult(OperationResult.Ok("账号已删除。"));
    }

    public Task<OperationResult> ResetPasswordAsync(
        string userName,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (!HasPermission(Permission.ManageAccounts))
        {
            return Task.FromResult(OperationResult.Fail("需要管理员权限。"));
        }

        if (string.IsNullOrEmpty(newPassword))
        {
            return Task.FromResult(OperationResult.Fail("密码不能为空。"));
        }

        var name = userName?.Trim() ?? "";
        if (name.Length == 0)
        {
            return Task.FromResult(OperationResult.Fail("用户名不能为空。"));
        }

        if (!_accounts.TryGetValue(name, out var account))
        {
            return Task.FromResult(OperationResult.Fail("账号不存在。"));
        }

        var storedName = _accounts.Keys.First(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
        if (Current is not null && string.Equals(storedName, Current.UserName, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(OperationResult.Fail("不能重置当前登录用户的密码，请修改自己的密码。"));
        }

        _accounts[storedName] = (newPassword, account.Role);
        return Task.FromResult(OperationResult.Ok("密码已重置。"));
    }

    public string? PasswordOf(string userName) =>
        _accounts.TryGetValue(userName, out var account) ? account.Password : null;
}
