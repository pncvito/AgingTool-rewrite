using System.Text.Json;
using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Audit;

public static class AuditUsers
{
    /// <summary>未登录时写入的用户名。</summary>
    public const string System = "系统";
}

/// <summary>调用方交给 <see cref="IOperationLog.Record"/> 的内容。用户名为空时记 <see cref="AuditUsers.System"/>。</summary>
public sealed record OperationLogWrite
{
    public string Category { get; init; } = "";

    public string Action { get; init; } = "";

    public string? Detail { get; init; }

    public bool Success { get; init; } = true;

    public DateTimeOffset? Time { get; init; }

    public string? UserName { get; init; }
}

/// <summary>JSONL 的一行。<c>Prev</c> 与 <c>Chain</c> 是哈希链字段（SPEC FR-37）。</summary>
public sealed class OperationLogEntry
{
    [JsonPropertyName("Time")]
    public DateTimeOffset Time { get; set; }

    [JsonPropertyName("User")]
    public string User { get; set; } = "";

    [JsonPropertyName("Category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("Action")]
    public string Action { get; set; } = "";

    [JsonPropertyName("Detail")]
    public string? Detail { get; set; }

    [JsonPropertyName("Success")]
    public bool Success { get; set; }

    [JsonPropertyName("Prev")]
    public string? Prev { get; set; }

    [JsonPropertyName("Chain")]
    public string? Chain { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public sealed record AuditQuery
{
    /// <summary>null 表示不限日期。</summary>
    public DateOnly? Day { get; init; }

    public string? UserName { get; init; }

    public string? Category { get; init; }

    /// <summary>匹配用户、类别、Action 和 Detail，不区分大小写。</summary>
    public string? Keyword { get; init; }
}

public sealed record AuditIntegrity
{
    public bool Intact { get; init; }

    public string Message { get; init; } = "";

    public static AuditIntegrity Ok { get; } = new() { Intact = true };

    public static AuditIntegrity Broken(string message) => new() { Message = message };
}

public sealed record AuditQueryResult(IReadOnlyList<OperationLogEntry> Entries, AuditIntegrity Integrity);

/// <summary>
/// 操作日志。界面最多显示最新 1000 条；<see cref="Query"/> 和 <see cref="ExportCsvAsync"/> 不截断。
/// 旧的无链行和文件末尾的半行不算篡改。
/// </summary>
public interface IOperationLog
{
    /// <summary>进入队列后立即返回，不阻塞急停路径。</summary>
    void Record(OperationLogWrite entry);

    /// <summary>最新的记录排在前面。同时给出所读范围内的哈希链结果。</summary>
    AuditQueryResult Query(AuditQuery query);

    /// <summary>与 <see cref="Query"/> 相同的结果。等待写锁时不阻塞调用线程。</summary>
    Task<AuditQueryResult> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default);

    Task<OperationResult> ExportCsvAsync(
        AuditQuery query,
        string filePath,
        CancellationToken cancellationToken = default);

    AuditIntegrity Verify(DateOnly day);

    /// <summary>把已经入队的记录写完。</summary>
    Task FlushAsync(CancellationToken cancellationToken = default);
}
