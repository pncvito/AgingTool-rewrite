namespace AgingTool.Shared.Contracts.Auth;

/// <summary>SPEC §2 与 FR-02～FR-08 中的账号常量。</summary>
public static class AuthConstants
{
    public const string BuiltInAdmin = "admin";

    public const string DefaultAdminPassword = "admin";

    /// <summary>新密码哈希以该前缀开头：<c>PBKDF2$迭代次数$盐$哈希</c>。</summary>
    public const string Pbkdf2HashPrefix = "PBKDF2$";

    public const int Pbkdf2Iterations = 100_000;

    public const int SaltLength = 16;

    public const int HashLength = 32;

    /// <summary><c>accounts.key</c> 的随机字节数，文件里用十六进制。</summary>
    public const int AccountsKeyBytes = 32;

    public const int MaxFailedLogins = 5;

    public static readonly TimeSpan LoginLockout = TimeSpan.FromMinutes(1);

    public const int MaxUserNameLength = 32;

    /// <summary>工程师和管理员的空闲锁定时间。操作员不锁定。</summary>
    public static readonly TimeSpan IdleLockAfter = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan IdleLockCheckInterval = TimeSpan.FromSeconds(30);
}
