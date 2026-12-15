using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Auth;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Auth;

public sealed class AuthModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IAuthService, AuthService>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}

/// <summary>组合根占位。登录与账号行为在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class AuthService : IAuthService
{
    public AccountInfo? Current => throw Pending();

    public string? AccountFileNotice => throw Pending();

#pragma warning disable CS0067
    public event Action? CurrentChanged;
#pragma warning restore CS0067

    public Task<LoginResult> LoginAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<LoginResult> LoginWithoutPasswordAsync(CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task LogoutAsync(CancellationToken cancellationToken = default) => throw Pending();

    public bool HasPermission(Permission permission) => throw Pending();

    public IReadOnlyList<AccountInfo> ListAccounts() => throw Pending();

    public Task<OperationResult> ChangeOwnPasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> AddAccountAsync(
        string userName,
        string password,
        UserRole role,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> DeleteAccountAsync(
        string userName,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> ResetPasswordAsync(
        string userName,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    private static NotImplementedException Pending() => new("IAuthService 的业务实现尚未接入。");
}
