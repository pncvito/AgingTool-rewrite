namespace AgingTool.Shared.Contracts.Aging;

/// <summary>
/// 一次运行的结束状态，JSON 字段名为 <c>FinalState</c>（ARCH §3.2）。
/// SPEC 没有单列数值，这里按 Completed、Stopped、Failed、Interrupted 从 0 编号。
/// </summary>
public enum AgingFinalState
{
    Completed = 0,
    Stopped = 1,
    Failed = 2,
    Interrupted = 3,
}

/// <summary>历史结果标签，与 SPEC §5.6 的完成、停止、故障、中断一致。</summary>
public static class AgingFinalStateNames
{
    /// <summary>中断原因必须包含这段文字（SPEC FR-33）。</summary>
    public const string InterruptedReason = "程序异常退出或断电";

    public static string Chinese(AgingFinalState state) => state switch
    {
        AgingFinalState.Completed => "完成",
        AgingFinalState.Stopped => "停止",
        AgingFinalState.Failed => "故障",
        AgingFinalState.Interrupted => "中断",
        _ => string.Empty,
    };
}
