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

    public IReadOnlyList<AccountInfo> ListAccounts() => [];

    public Task<OperationResult> ChangeOwnPasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (Current is null)
        {
            return Task.FromResult(OperationResult.Fail("未登录。"));
        }

        if (!_accounts.TryGetValue(Current.UserName, out var account) || account.Password != oldPassword)
        {
            return Task.FromResult(OperationResult.Fail("旧密码不正确。"));
        }

        _accounts[Current.UserName] = (newPassword, account.Role);
        return Task.FromResult(OperationResult.Ok("密码已修改。"));
    }

    public Task<OperationResult> AddAccountAsync(
        string userName,
        string password,
        UserRole role,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<OperationResult> DeleteAccountAsync(string userName, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<OperationResult> ResetPasswordAsync(
        string userName,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
