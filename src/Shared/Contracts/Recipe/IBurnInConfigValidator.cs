namespace AgingTool.Shared.Contracts.Recipe;

/// <summary>结构校验，不访问板卡，也不代替预检的硬件引用和软行程检查。</summary>
public interface IBurnInConfigValidator
{
    /// <summary>同一步骤里的气缸与该步 DO 不能指向同一输出。校验失败时调用方不得保存。</summary>
    BurnInValidationResult Validate(BurnInConfig config);
}

public sealed record BurnInValidationResult
{
    public bool IsValid { get; init; }

    public IReadOnlyList<BurnInValidationError> Errors { get; init; } = [];

    public static BurnInValidationResult Valid { get; } = new() { IsValid = true };

    public static BurnInValidationResult Invalid(IReadOnlyList<BurnInValidationError> errors) =>
        new() { IsValid = false, Errors = errors };
}

public sealed record BurnInValidationError
{
    public int? TaskIndex { get; init; }

    public string? TaskName { get; init; }

    public string Message { get; init; } = "";
}
