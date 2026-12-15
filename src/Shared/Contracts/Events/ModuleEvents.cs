using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;

namespace AgingTool.Shared.Contracts.Events;

/// <summary>
/// 跨模块事件的载荷。它们是普通 record，由组合根里的 PubSubEvent&lt;T&gt; 承载。
/// 本程序集不引用 Prism。
/// </summary>
public sealed record AgingRunUpdatedEvent(AgingRunData Run);

public sealed record AgingSessionFinishedEvent(AgingSessionRecord Session);

public sealed record AgingReportGeneratedEvent(DateOnly Day, string? FilePath, bool Success, string Message);

public sealed record AlarmChangedEvent(
    IReadOnlyList<AlarmInfo> Active,
    AlarmSeverity? HighestSeverity,
    bool IsMuted);
