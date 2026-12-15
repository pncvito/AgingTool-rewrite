using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Motion;

/// <summary>
/// 软行程。文件是以轴名为键的对象，值含 Min、Max，以及可选的 Source、UpdatedAt。
/// 读取允许 <c>//</c> 注释，属性名大小写不敏感。
/// 缺少文件时返回空字典。损坏或无读权限时抛出，不能当成空行程放行。
/// </summary>
public interface IAxisTravelStore
{
    IReadOnlyDictionary<string, AxisTravel> Load();

    /// <summary>按轴名更新或追加，不删除其他轴。名称为空，或 Min 大于 Max 时失败。</summary>
    Task<OperationResult> SaveAxisAsync(
        string axisName,
        AxisTravel travel,
        CancellationToken cancellationToken = default);
}
