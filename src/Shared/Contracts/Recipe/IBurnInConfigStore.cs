using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Recipe;

public enum BurnInLoadStatus
{
    /// <summary>解析了现有文件。</summary>
    Loaded = 0,

    /// <summary>文件不存在。返回默认配置，且尚未写盘。</summary>
    Missing = 1,

    /// <summary>无法解析。实现把原文件备份为 <c>.corrupt</c> 后返回默认配置，不自动写回新文件。</summary>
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
/// 加载并原子保存 <c>BurnIn.json</c>。反序列化属性名大小写不敏感。
/// 保存写入调用方给出的模型，包含仅文件字段和 <see cref="BurnInConfig.ExtensionData"/>。
/// 老化处于预检、运行、暂停或停止中时保存必须失败，且不改文件。
/// </summary>
public interface IBurnInConfigStore
{
    BurnInLoadResult Load();

    Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default);
}
