namespace AgingTool.Shared.Contracts.Alarm;

/// <summary>
/// 活动告警。同一 <see cref="AlarmCode"/> 同时只有一条；再次 Raise 会替换它并刷新时间，且不取消消音。
/// 消音只停蜂鸣器，不移除告警。新出现的代码会取消消音，使该告警可以再响。
/// Clear 与 ClearAll 不消音，也不抑制后续重报。
/// </summary>
public interface IAlarmService
{
    /// <summary>按发生时间从早到晚的快照。</summary>
    IReadOnlyList<AlarmInfo> Active { get; }

    AlarmSeverity? HighestSeverity { get; }

    bool IsMuted { get; }

    event Action? Changed;

    void Raise(AlarmCode code, AlarmSeverity severity, string message);

    bool IsActive(AlarmCode code);

    void Clear(AlarmCode code);

    void ClearAll();

    void Mute();
}
