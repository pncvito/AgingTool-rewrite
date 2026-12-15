namespace AgingTool.Shared.Contracts.Aging;

/// <summary>
/// 一次运行的结束状态，供内存使用。
/// 历史文件里的 <c>FinalState</c> 是 <see cref="StoredFinalState"/> 字符串或 null。
/// </summary>
public enum AgingFinalState
{
    Completed = 0,
    Stopped = 1,
    Failed = 2,
    Interrupted = 3,
}

/// <summary>历史 JSON 中的 <c>FinalState</c> 文本。共享 JSON 选项不把枚举从字符串转回来。</summary>
public static class StoredFinalState
{
    public const string Completed = "Completed";

    public const string Stopped = "Stopped";

    public const string Failed = "Failed";

    public const string Interrupted = "Interrupted";

    /// <summary>中断原因必须包含这段文字（SPEC FR-33）。</summary>
    public const string InterruptedReason = "程序异常退出或断电";

    public static string From(AgingFinalState state) => state switch
    {
        AgingFinalState.Completed => Completed,
        AgingFinalState.Stopped => Stopped,
        AgingFinalState.Failed => Failed,
        AgingFinalState.Interrupted => Interrupted,
        _ => state.ToString(),
    };
}
