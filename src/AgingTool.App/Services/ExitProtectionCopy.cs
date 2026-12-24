namespace AgingTool.App.Services;

/// <summary>Chinese copy for exit, switch-user, and session-end protection (SPEC FR-14).</summary>
public static class ExitProtectionCopy
{
    public const string ExitConfirm =
        "老化正在进行。退出将停止老化并完成收尾。是否退出？";

    public const string SwitchUserConfirm =
        "老化正在进行。切换用户将停止老化并完成收尾。是否切换用户？";

    public const string StopFailedPrefix = "停止老化失败，已取消退出：";

    public const string SwitchStopFailedPrefix = "停止老化失败，已取消切换用户：";

    public const string AgingBlocksSessionEnd =
        "老化正在进行，已拦截关机或注销。请先停止老化。如需继续，请在系统提示中选择“仍要关机”。";

    public const string ResetBlocksSessionEnd =
        "正在复位板卡，已拦截关机或注销。请等待复位完成。如需继续，请在系统提示中选择“仍要关机”。";

    public const string HomeBlocksSessionEnd =
        "正在回零，已拦截关机或注销。请等待回零结束或先停止。如需继续，请在系统提示中选择“仍要关机”。";

    public const string FindTravelBlocksSessionEnd =
        "正在寻限位，已拦截关机或注销。请等待寻限位结束或先停止。如需继续，请在系统提示中选择“仍要关机”。";

    public const string SessionEndAuditAction = "关机拦截";

    public const string SessionEndAuditCategory = "系统";
}
