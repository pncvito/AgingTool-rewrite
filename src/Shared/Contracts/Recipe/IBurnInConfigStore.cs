using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Recipe;

public enum BurnInLoadStatus
{
    /// <summary>解析了现有文件。</summary>
    Loaded = 0,

    /// <summary>文件不存在。返回默认配置，且尚未写盘。</summary>
    Missing = 1,

    /// <summary>
    /// 保留值。无法解析时 <see cref="IBurnInConfigStore.Load"/> 抛出
    /// <see cref="System.IO.InvalidDataException"/>，不返回该状态，也不改动原文件。
    /// 保存时才把损坏文件复制为 <c>.corrupt</c>。
    /// </summary>
    ResetAfterCorrupt = 2,
}

public sealed record BurnInLoadResult
{
    public BurnInLoadStatus Status { get; init; }

    public string Message { get; init; } = "";

    public BurnInConfig Config { get; init; } = new();

    public static BurnInLoadResult LoadedFromDisk(BurnInConfig config) =>
        new() { Status = BurnInLoadStatus.Loaded, Config = config };

    public static BurnInLoadResult FileMissing() =>
        new() { Status = BurnInLoadStatus.Missing };

    public static BurnInLoadResult Corrupt(string message) =>
        new() { Status = BurnInLoadStatus.ResetAfterCorrupt, Message = message };
}

/// <summary>
/// 加载并原子保存 <c>BurnIn.json</c>。属性名大小写不敏感，允许注释和尾随逗号。
/// 保存先读现有文件，只覆盖界面维护的字段：<c>RepeatTimes</c>、<c>Tasks</c>、<c>RunMode</c>、
/// <c>DurationHours</c>、<c>AccuracyTolerance</c>、<c>AccuracySampleInterval</c>。
/// <c>MutexGroups</c>、<c>EndStep</c>、<c>DryRun</c>、<c>MaxConsecutiveFailures</c>、
/// <c>StopOnDiAssertFail</c>、<c>StopOnAxisAlarm</c> 和未知属性保持文件中的值。
/// 无法解析时加载抛出 <see cref="System.IO.InvalidDataException"/> 且不改文件。
/// 保存遇到无法解析的现有文件时，把它复制为 <c>BurnIn.json.corrupt</c>（覆盖旧备份）再写入新内容。
/// 保存不跑结构校验，因此磁盘上无效的仅文件字段不会挡住界面保存。
/// 老化处于预检、运行、暂停或停止中时保存必须失败，且不改文件。
/// </summary>
public interface IBurnInConfigStore
{
    BurnInLoadResult Load();

    Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default);
}
