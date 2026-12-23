using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeAuthService : IAuthService
{
    public AccountInfo? Current { get; set; }

    public string? AccountFileNotice => null;

    public event Action? CurrentChanged;

    public bool HasPermission(Permission permission) =>
        Current is not null && RolePermissions.Grants(Current.Role, permission);

    public void SignIn(string userName, UserRole role)
    {
        Current = new AccountInfo { UserName = userName, Role = role };
        CurrentChanged?.Invoke();
    }

    public Task<LoginResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<LoginResult> LoginWithoutPasswordAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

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
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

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
