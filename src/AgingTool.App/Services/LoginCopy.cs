namespace AgingTool.App.Services;

/// <summary>Chinese copy for the login window and session prompts (SPEC §5.1, FR-05–07).</summary>
public static class LoginCopy
{
    public const string WindowTitle = "登录";

    public const string ProductName = "AgingTool";

    public const string UserNameLabel = "用户名";

    public const string PasswordLabel = "密码";

    public const string LoginButton = "登录";

    public const string DefaultPasswordReminder = "当前仍是初始密码，请尽快修改。";

    public const string SwitchUserConfirm = "确定要切换用户吗？";

    public const string SwitchUserFailedPrefix = "切换用户失败：";

    public const string LoginFailedPrefix = "登录失败：";

    public static string LockoutCountdown(int remainingSeconds) =>
        "账号已锁定，请 " + remainingSeconds + " 秒后再试。";
}
