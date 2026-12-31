using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Shared.Contracts.History;

public sealed record HistoryQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>包含匹配，不区分大小写。null 或空白表示不过滤。</summary>
    public string? OperatorName { get; init; }
}

/// <summary>按结束日重生成日报表。签名与 <c>IBurnInReportService.GenerateAsync</c> 一致。</summary>
public delegate Task EndDayReportRefresh(DateOnly endDay, CancellationToken cancellationToken);

/// <summary>
/// 日历史和精度明细。查询返回会话，不把精度文件并进结果。
/// 日文件是 <see cref="AgingSessionRecord"/> 的 JSON 数组，按 <c>StartTime</c> 的本地日期命名，并按 <c>Id</c> 更新。
/// 精度文件是 <see cref="AccuracyRecord"/> 的 JSON 数组。报表另按结束日汇总。
/// </summary>
public interface IHistoryService
{
    Task RecordSessionAsync(AgingSessionRecord session, CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取 From 到 To（含）这些本地日期的日文件。两者都为空时读取全部日文件。
    /// 再按操作员做包含匹配。同一 <c>Id</c> 只返回一条。不截断。
    /// 结果按开始时间从新到旧。损坏的日文件跳过并留在原地。
    /// </summary>
    IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query);

    /// <summary>
    /// 与 <see cref="Query"/> 相同的结果。等待文件锁时不阻塞调用线程。
    /// </summary>
    Task<IReadOnlyList<AgingSessionRecord>> QueryAsync(
        HistoryQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取 <c>Data/History/Accuracy/{id}.json</c>。
    /// 没有该文件时，返回日文件里仍嵌着的同 Id 明细；两边都没有则返回 null。
    /// 损坏的精度文件备份为 <c>{file}.{yyyyMMddHHmmss}.corrupt</c> 后返回 null。
    /// </summary>
    IReadOnlyList<AccuracyRecord>? GetAccuracy(string runId);

    /// <summary>
    /// 删除精度目录里修改时间早于 <see cref="AgingLimits.AccuracyRetention"/> 的 <c>*.json</c>。
    /// 日文件和 <c>.corrupt</c> 备份保留。返回删除的文件数。
    /// </summary>
    int DeleteExpiredAccuracy();

    /// <summary>
    /// 补记 <c>EndTime</c> 仍为空、且开始于本地今天零点往前 30 天之内的运行。
    /// 已有 <c>EndTime</c> 的记录视为结束，即使没有 <c>FinalState</c>。
    /// 结束时间取事件、故障和「开始时间 + 完成轮次 × 平均周期」中最晚的一个，且不超过现在。
    /// 已有失败原因时保持原文；没有原因时写 <see cref="StoredFinalState.InterruptedReason"/>。
    /// <paramref name="refreshEndDayReport"/> 只是钩子，留给 T11/T12 接到报表服务。本方法不生成报表。
    /// </summary>
    Task<IReadOnlyList<AgingSessionRecord>> RecoverInterruptedAsync(
        EndDayReportRefresh? refreshEndDayReport = null,
        CancellationToken cancellationToken = default);
}
