using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Aging;

/// <summary>
/// 老化状态机。只能从 Idle、Stopped、Faulted 启动。
/// 界面不调用暂停；<see cref="PauseAsync"/> 保留，物理启动按钮只在 Paused 时调用 <see cref="ResumeAsync"/>。
/// 先更新 <see cref="State"/> 和 <see cref="Current"/>，再触发对应事件。
/// </summary>
public interface IAgingEngine
{
    AgingEngineState State { get; }

    /// <summary>老化轴回零进行中。关机拦截需要查询该状态（SPEC FR-14）。</summary>
    bool IsHoming { get; }

    /// <summary>退出过程中禁止再启动老化或老化轴回零。</summary>
    void PreventStartOnExit()
    {
    }

    string? ActiveRunId { get; }

    AgingRunData Current { get; }

    event Action<AgingEngineState>? StateChanged;

    event Action<AgingRunData>? ProgressUpdated;

    event Action<RunEvent>? RunLog;

    /// <summary>
    /// 读取磁盘上的 BurnIn.json，按 <see cref="PrecheckStep"/> 预检，通过后进入 Running。
    /// 试运行规则见 <see cref="PrecheckRules"/>。任一步失败进入 Faulted（若已被停止则按取消结束），并给出中文原因。
    /// </summary>
    Task<OperationResult> StartAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> PauseAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> ResumeAsync(CancellationToken cancellationToken = default);

    /// <summary>取消流程并减速停。预检期间保持 Stopping，最终为 Stopped，不进入 Running。无安全中止时关闭 DO 并收尾回起点。</summary>
    Task<OperationResult> StopAsync(CancellationToken cancellationToken = default);

    /// <summary>安全中止。进行中的运动减速停止，不回起点，结束本次运行，状态为 Faulted。<paramref name="reason"/> 写入本次失败原因。急停全轴由急停/安全回路处理路径另行下发。</summary>
    Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按轴的 HomeOrder（1～4）分批回零。老化已离开 Idle、Stopped、Faulted，或安全输入不完整时失败。
    /// 回零被停止或急停打断时失败，且该轴 <c>IsHomed</c> 仍为 false。本方法不启动老化。
    /// </summary>
    Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default);
}
