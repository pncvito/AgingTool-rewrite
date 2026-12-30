namespace AgingTool.App.Services;

/// <summary>Chinese copy for exit, switch-user, and session-end protection (SPEC FR-14).</summary>
public static class ExitProtectionCopy
{
    public const string ExitConfirm =
        "老化正在进行，退出程序会停止本次老化。\n确定退出？";

    public const string ResetExitConfirm =
        "板卡正在复位，退出程序将中断复位并断开板卡。\n确定退出？";

    public const string HomeExitConfirm =
        "设备正在执行轴回零，退出程序将中断回零并停止轴。\n确定退出？";

    public const string FindTravelExitConfirm =
        "设备正在自动寻限位，退出程序将中断寻限位并停止轴。\n确定退出？";

    public const string StopFailedPrefix = "停止老化失败，已取消退出：";

    public const string HomeStopFailed = "回零未能在超时前停止，已取消退出。";

    public const string FindTravelStopFailed = "寻限位未能在超时前停止，已取消退出。";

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
