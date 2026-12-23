using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Navigation;

/// <summary>Chinese role labels for the title bar (AC-38.2).</summary>
public static class RoleDisplay
{
    public const string SignedOut = "未登录";

    public static string ToChinese(UserRole role) => role switch
    {
        UserRole.Admin => "管理员",
        UserRole.Engineer => "工程师",
        UserRole.Operator => "操作员",
        _ => SignedOut,
    };

    public static string FormatUser(AccountInfo? account)
    {
        if (account is null)
        {
            return SignedOut;
        }

        return account.UserName + "（" + ToChinese(account.Role) + "）";
    }
}
