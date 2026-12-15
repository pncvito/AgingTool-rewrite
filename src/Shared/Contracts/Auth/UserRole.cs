namespace AgingTool.Shared.Contracts.Auth;

/// <summary>账号角色。数值与 SPEC §2 表一致。</summary>
public enum UserRole
{
    Operator = 0,
    Engineer = 1,
    Admin = 2,
}
