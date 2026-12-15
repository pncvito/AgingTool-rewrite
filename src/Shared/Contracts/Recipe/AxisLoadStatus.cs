namespace AgingTool.Shared.Contracts.Recipe;

/// <summary>
/// 轴负载。JSON 字段名是 <c>LoadStatus</c>（SPEC §6.3）。
/// 该表没有给出枚举数值，这里 <c>NoLoad = 0</c>、<c>Load = 1</c>。
/// </summary>
public enum AxisLoadStatus
{
    NoLoad = 0,
    Load = 1,
}
