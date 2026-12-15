using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Shared.Contracts.History;

public sealed record HistoryQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>不区分大小写。null 或空白表示不过滤。</summary>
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
    /// 再按操作员过滤。同一 <c>Id</c> 只返回一条。不截断。
    /// </summary>
    IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query);

    /// <summary>
    /// 读取 <c>Data/History/Accuracy/{id}.json</c>。没有文件时返回 null。
    /// 损坏的文件备份为 <c>.corrupt</c> 后也返回 null。
    /// </summary>
    IReadOnlyList<AccuracyRecord>? GetAccuracy(string runId);

    /// <summary>
    /// 删除精度目录里修改时间早于 <see cref="AgingLimits.AccuracyRetention"/> 的 <c>*.json</c>。
    /// 日文件和 <c>.corrupt</c> 备份保留。返回删除的文件数。
    /// </summary>
    int DeleteExpiredAccuracy();

    /// <summary>
    /// 将最近 <see cref="AgingLimits.InterruptedLookback"/> 内开始、且 <c>FinalState</c> 仍为空的运行补记为中断。
    /// 记为失败，原因含 <see cref="StoredFinalState.InterruptedReason"/>。更早的未结束运行保持原样。
    /// 每个新的结束日调用一次 <paramref name="refreshEndDayReport"/>。
    /// </summary>
    Task<IReadOnlyList<AgingSessionRecord>> RecoverInterruptedAsync(
        EndDayReportRefresh? refreshEndDayReport = null,
        CancellationToken cancellationToken = default);
}
