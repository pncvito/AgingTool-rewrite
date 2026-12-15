using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Shared.Contracts.History;

public sealed record HistoryQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>不区分大小写。null 或空白表示不过滤。</summary>
    public string? OperatorName { get; init; }
}

/// <summary>
/// 日历史和精度明细。查询不含精度明细。
/// 一条会话只写在 <c>StartTime</c> 本地日期的日文件里，并按 RunId 更新。报表另按结束日汇总。
/// </summary>
public interface IHistoryService
{
    Task RecordSessionAsync(AgingSessionRecord session, CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取 From 到 To（含）这些本地日期的日文件。两者都为空时读取全部日文件。
    /// 再按操作员过滤。同一 RunId 只返回一条。不截断，不含精度明细。
    /// </summary>
    IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query);

    /// <summary>没有明细文件时返回 null。损坏的文件备份为 <c>.corrupt</c> 后也返回 null。</summary>
    AccuracyDocument? GetAccuracy(string runId);
}
