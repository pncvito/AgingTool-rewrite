namespace AgingTool.Shared.Contracts;

/// <summary>命令式调用的成功或失败。预期内的拒绝走这个结果，不抛异常。</summary>
public sealed record OperationResult(bool Success, string Message)
{
    public static OperationResult Ok(string message = "") => new(true, message);

    public static OperationResult Fail(string message) => new(false, message);
}
