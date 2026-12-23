using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;

namespace AgingTool.Shared.Contracts.Events;

/// <summary>跨模块事件的载荷。它们是普通 record，不依赖 UI 或模块框架类型。</summary>
public sealed record AgingRunUpdatedEvent(AgingRunData Run);

public sealed record AgingSessionFinishedEvent(AgingSessionRecord Session);

public sealed record AgingReportGeneratedEvent(DateOnly Day, string? FilePath, bool Success, string Message);

public sealed record AlarmChangedEvent(
    IReadOnlyList<AlarmInfo> Active,
    AlarmSeverity? HighestSeverity,
    bool IsMuted);

/// <summary>
/// Auth 操作的审计载荷。由 <c>IAuthService</c> 发布，审计粘合订阅后写入操作日志。
/// <see cref="SignatureTampered"/> 与 <see cref="AccountFileNotice"/> 同时驱动告警。
/// </summary>
public sealed record AuthAuditEvent(
    string UserName,
    string Category,
    string Action,
    string? Detail,
    bool Success,
    bool SignatureTampered = false,
    bool AccountFileNotice = false);
