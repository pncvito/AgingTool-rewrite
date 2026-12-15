namespace AgingTool.Shared.Contracts.Aging;

/// <summary>
/// 老化状态机。名称与 SPEC FR-15、ARCH §3.2 一致。
/// SPEC 没有单列数值，这里按该顺序从 0 编号。
/// </summary>
public enum AgingEngineState
{
    Idle = 0,
    Prechecking = 1,
    Running = 2,
    Paused = 3,
    Stopping = 4,
    Stopped = 5,
    Faulted = 6,
}

/// <summary>运行监控状态文案，与 SPEC §5.3 一致。空闲对应 FR-10。</summary>
public static class AgingEngineStateNames
{
    public static string Chinese(AgingEngineState state) => state switch
    {
        AgingEngineState.Idle => "空闲",
        AgingEngineState.Prechecking => "预检中",
        AgingEngineState.Running => "运行中",
        AgingEngineState.Paused => "已暂停",
        AgingEngineState.Stopping => "停止中",
        AgingEngineState.Stopped => "已停止",
        AgingEngineState.Faulted => "故障",
        _ => string.Empty,
    };
}
