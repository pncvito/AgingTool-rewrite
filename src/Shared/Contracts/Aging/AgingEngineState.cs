namespace AgingTool.Shared.Contracts.Aging;

/// <summary>
/// 老化状态机。名称与 SPEC FR-15、ARCH §3.2 一致。
/// SPEC 没有单列数值，这里按该顺序从 0 编号。此枚举不写入历史文件。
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
