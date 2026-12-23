namespace AgingTool.Shared.Contracts.Alarm;

/// <summary>告警严重度。数值与现场契约一致，最高严重度取活动告警中的最大值。</summary>
public enum AlarmSeverity
{
    Warning = 0,
    Error = 1,
    Critical = 2,
}

/// <summary>告警代码。数值与现场契约一致。</summary>
public enum AlarmCode
{
    AxisAlarm = 1000,
    CylinderFault = 1004,
    IoFault = 1005,
    CommunicationLost = 2000,
    EmergencyStop = 2001,
    SafetyInterlock = 2002,
    SafetyDoorOpen = 2003,
    SafetyGratingBlocked = 2004,
    EmergencyStopCommandFailed = 2005,
    SafetyReadFailed = 2006,
    HistoryWriteFailed = 3001,
    RecipeLoadFailed = 4000,
    PrecheckFailed = 5000,
    /// <summary>账号签名校验失败，或账号文件校验后给出 <c>AccountFileNotice</c>。</summary>
    AccountIntegrity = 6000,
}

public sealed record AlarmInfo
{
    public AlarmCode Code { get; init; }

    public AlarmSeverity Severity { get; init; }

    public string Message { get; init; } = "";

    public DateTimeOffset RaisedAt { get; init; }
}
