namespace AgingTool.Shared.Contracts.Alarm;

/// <summary>
/// 活动告警。同一 <see cref="AlarmCode"/> 同时只有一条。
/// 更低严重度的再次 Raise 被忽略。代码、严重度和文本都相同的再次 Raise 不刷新时间，也不通知。
/// 消音只停蜂鸣器，不移除告警；没有活动告警时消音无效。
/// 只有新出现的代码，或同一代码的严重度升高，会取消消音。
/// 清除最后一条告警或 <see cref="ClearAll"/> 会取消消音。清除不抑制后续重报。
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
