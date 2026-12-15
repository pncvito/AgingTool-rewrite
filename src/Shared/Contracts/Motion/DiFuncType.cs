namespace AgingTool.Shared.Contracts.Motion;

/// <summary>
/// <c>DI.json</c> 的功能类型。数值与 SPEC §6.2 表一致。
/// 安全回路不在此枚举内，输入名是 <see cref="SafetyInputNames.SafetyCircuitStatus"/>。
/// </summary>
public enum DiFuncType
{
    None = 0,
    Start = 1,
    Stop = 2,
    EStop = 3,
    Reset = 4,
    Door = 5,
    Grating = 6,
    Custom = 7,
}
