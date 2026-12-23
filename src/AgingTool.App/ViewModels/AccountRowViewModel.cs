using AgingTool.App.Navigation;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.ViewModels;

/// <summary>One account-management grid row with Chinese role and status labels.</summary>
public sealed class AccountRowViewModel
{
    public AccountRowViewModel(AccountInfo account)
    {
        ArgumentNullException.ThrowIfNull(account);
        UserName = account.UserName;
        Role = account.Role;
        RoleDisplay = Navigation.RoleDisplay.ToChinese(account.Role);
        // IAuthService.ListAccounts returns stored accounts only. There is no
        // disable flag, and failed-login lockout is not exposed on AccountInfo.
        StatusText = "启用";
        LockText = "未锁定";
    }

    public string UserName { get; }

    public UserRole Role { get; }

    public string RoleDisplay { get; }

    public string StatusText { get; }

    public string LockText { get; }
}
