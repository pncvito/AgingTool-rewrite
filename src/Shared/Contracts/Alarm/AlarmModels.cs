namespace AgingTool.Shared.Contracts.Alarm;

/// <summary>
/// 告警严重度。数值按从低到高排列，最高严重度取活动告警中的最大值。
/// SPEC 没有单列数值表。
/// </summary>
public enum AlarmSeverity
{
    Information = 0,
    Warning = 1,
    Error = 2,
    Critical = 3,
}

/// <summary>
/// 告警代码。名称覆盖 SPEC 里会分别出现的安全、通讯和动作故障。
/// SPEC 没有单列数值表，这里从 1 起编号，0 不表示活动告警。
/// </summary>
public enum AlarmCode
{
    None = 0,
    EmergencyStop = 1,
    SafetyCircuitOpen = 2,
    SafetyDoorOpen = 3,
    GratingBlocked = 4,
    CommunicationLost = 5,
    SafetyInputReadFailed = 6,
    SafetyInputMissing = 7,
    AxisAlarm = 8,
    AxisNotStopped = 9,
    CylinderSensor = 10,
    CylinderTimeout = 11,
    PrecheckFailed = 12,
    MotionFault = 13,
}

public sealed record AlarmInfo
{
    public AlarmCode Code { get; init; }

    public AlarmSeverity Severity { get; init; }

    public string Message { get; init; } = "";

    public DateTimeOffset RaisedAt { get; init; }
}
