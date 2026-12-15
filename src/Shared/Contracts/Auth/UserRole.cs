namespace AgingTool.Shared.Contracts.Auth;

/// <summary>账号角色。数值与 SPEC §2 表一致。</summary>
public enum UserRole
{
    Operator = 0,
    Engineer = 1,
    Admin = 2,
}

/// <summary>标题栏角色中文，与 SPEC FR-38.2 一致。</summary>
public static class UserRoleNames
{
    public static string Chinese(UserRole role) => role switch
    {
        UserRole.Operator => "操作员",
        UserRole.Engineer => "工程师",
        UserRole.Admin => "管理员",
        _ => string.Empty,
    };
}
