namespace AgingTool.Shared.Contracts.Auth;

/// <summary>
/// 权限名称与 SPEC §2 表一致。该表没有数值，这里按表中顺序从 0 编号。
/// 账号文件保存角色，不保存权限位。
/// </summary>
public enum Permission
{
    ViewStatus = 0,
    StartAging = 1,
    ManualDebug = 2,
    EditRecipe = 3,
    ViewAuditLog = 4,
    ManageAccounts = 5,
}

/// <summary>SPEC §2 的角色与权限对照。</summary>
public static class RolePermissions
{
    public static bool Grants(UserRole role, Permission permission) => permission switch
    {
        Permission.ViewStatus or Permission.StartAging or Permission.ViewAuditLog => true,
        Permission.ManualDebug or Permission.EditRecipe => role is UserRole.Engineer or UserRole.Admin,
        Permission.ManageAccounts => role == UserRole.Admin,
        _ => false,
    };
}
