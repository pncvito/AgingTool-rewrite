namespace AgingTool.Modules.Aging;

/// <summary>
/// 写入 <c>AgingRunData.Message</c> 的状态切换原因。
/// T13 审计粘合按这些原文区分开始失败、用户停止和普通故障。
/// </summary>
internal static class AgingReasons
{
    public const string UserStart = "用户开始";

    public const string PrecheckPassed = "预检通过";

    public const string StartFailed = "启动失败";

    public const string StartCancelled = "启动已取消";

    public const string UserStop = "用户停止";

    public const string UserPause = "用户暂停";

    public const string UserResume = "用户继续";

    public const string Completed = "老化完成";

    public const string WrappedUp = "已收尾";

    public const string Stopped = "已停止";
}
