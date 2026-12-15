using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Motion;

/// <summary>
/// 软行程。读取允许 <c>//</c> 注释，属性名大小写不敏感。
/// 缺少文件不是错误；损坏、无读权限、空名或重复名不能当成空行程放行。
/// </summary>
public interface IAxisTravelStore
{
    AxisTravelLoadResult Load();

    /// <summary>按轴名更新或追加，不删除其他轴。名称为空，或 Min 大于 Max 时失败。</summary>
    Task<OperationResult> SaveAxisAsync(
        string axisName,
        double min,
        double max,
        CancellationToken cancellationToken = default);
}
