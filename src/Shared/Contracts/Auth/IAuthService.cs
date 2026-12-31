using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Auth;

/// <summary>
/// 登录、免密维护登录、登出、权限和账号维护。
/// 失败锁定按账号名不区分大小写，连续错 5 次锁 1 分钟；维护快捷键不受锁定影响。
/// </summary>
public interface IAuthService
{
    AccountInfo? Current { get; }

    /// <summary>账号文件丢失并已恢复默认 admin 时的提示；没有提示时为 null。</summary>
    string? AccountFileNotice { get; }

    event Action? CurrentChanged;

    Task<LoginResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default);

    /// <summary>Ctrl+Shift+Alt+F8。始终可用，以 admin 登录且不校验密码。</summary>
    Task<LoginResult> LoginWithoutPasswordAsync(CancellationToken cancellationToken = default);

    Task LogoutAsync(CancellationToken cancellationToken = default);

    bool HasPermission(Permission permission);

    Task<IReadOnlyList<AccountInfo>> ListAccountsAsync(CancellationToken cancellationToken = default);

    /// <summary>修改自己的密码。旧密码必须正确，新密码不能为空。</summary>
    Task<OperationResult> ChangeOwnPasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 添加账号。去首尾空格后非空、不超过 <see cref="AuthConstants.MaxUserNameLength"/>、
    /// 不区分大小写不得重名、密码非空。仅管理员。
    /// </summary>
    Task<OperationResult> AddAccountAsync(
        string userName,
        string password,
        UserRole role,
        CancellationToken cancellationToken = default);

    /// <summary>不能删除当前登录用户，不能删除内置 admin，且必须留下至少一名管理员。</summary>
    Task<OperationResult> DeleteAccountAsync(string userName, CancellationToken cancellationToken = default);

    Task<OperationResult> ResetPasswordAsync(
        string userName,
        string newPassword,
        CancellationToken cancellationToken = default);
}
