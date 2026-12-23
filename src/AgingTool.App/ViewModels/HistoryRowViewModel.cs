using System.Globalization;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.App.ViewModels;

/// <summary>One history grid row. Failed and interrupted runs bind <see cref="Success"/> so the view can mark them red.</summary>
public sealed class HistoryRowViewModel
{
    public HistoryRowViewModel(AgingSessionRecord session, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(session);
        Session = session;
        Id = session.Id ?? "";
        StartTime = session.StartTime;
        EndTime = session.EndTime;
        StartTimeText = FormatTime(session.StartTime);
        EndTimeText = session.EndTime is { } end ? FormatTime(end) : "";
        DurationText = FormatDuration(session, now);
        ModeCyclesText = FormatModeCycles(session);
        Operator = session.Operator ?? "";
        ResultText = FormatResult(session);
        AlarmAccuracyText = FormatAlarmAccuracy(session);
        LineStationText = FormatLineStation(session);
        FailureReason = session.FailureReason ?? "";
        Success = IsSuccess(session);
        ReportDay = session.EndTime is { } ended
            ? DateOnly.FromDateTime(ended.ToLocalTime().DateTime)
            : DateOnly.FromDateTime(session.StartTime.ToLocalTime().DateTime);
    }

    public AgingSessionRecord Session { get; }

    public string Id { get; }

    public DateTimeOffset StartTime { get; }

    public DateTimeOffset? EndTime { get; }

    public DateOnly ReportDay { get; }

    public string StartTimeText { get; }

    public string EndTimeText { get; }

    public string DurationText { get; }

    public string ModeCyclesText { get; }

    public string Operator { get; }

    public string ResultText { get; }

    public string AlarmAccuracyText { get; }

    public string LineStationText { get; }

    public string FailureReason { get; }

    public bool Success { get; }

    internal static string FormatTime(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal static string FormatResult(AgingSessionRecord session)
    {
        if (session.EndTime is null && string.IsNullOrWhiteSpace(session.FinalState))
        {
            return "运行中";
        }

        return session.FinalState switch
        {
            StoredFinalState.Completed => "完成",
            StoredFinalState.Stopped => "停止",
            StoredFinalState.Failed => "故障",
            StoredFinalState.Interrupted => "中断",
            null or "" => session.IsSuccess ? "完成" : "故障",
            _ => session.FinalState,
        };
    }

    private static bool IsSuccess(AgingSessionRecord session)
    {
        if (session.EndTime is null && string.IsNullOrWhiteSpace(session.FinalState))
        {
            return true;
        }

        if (session.FinalState is StoredFinalState.Failed or StoredFinalState.Interrupted)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(session.FinalState))
        {
            return session.IsSuccess;
        }

        return session.FinalState is StoredFinalState.Completed or StoredFinalState.Stopped;
    }

    private static string FormatDuration(AgingSessionRecord session, DateTimeOffset now)
    {
        var end = session.EndTime ?? now;
        var span = end - session.StartTime;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        var hours = (int)span.TotalHours;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{hours:00}:{span.Minutes:00}:{span.Seconds:00}");
    }

    private static string FormatModeCycles(AgingSessionRecord session)
    {
        if (session.RunMode == RunMode.Duration)
        {
            var hours = session.DurationHours.ToString("0.##", CultureInfo.InvariantCulture);
            return $"时长 {hours} 小时 / {session.CompletedCycles} 轮";
        }

        return $"循环 {session.CompletedCycles}/{session.TotalCycles}";
    }

    private static string FormatAlarmAccuracy(AgingSessionRecord session)
    {
        var stats = session.Stats ?? new AgingRunStats();
        return $"告警 {stats.AlarmCount} / 精度 {stats.AccuracyFails}/{stats.AccuracyChecks}";
    }

    private static string FormatLineStation(AgingSessionRecord session)
    {
        var id = session.MachineId?.Trim() ?? "";
        var name = session.MachineName?.Trim() ?? "";
        if (id.Length == 0)
        {
            return name;
        }

        if (name.Length == 0 || string.Equals(id, name, StringComparison.Ordinal))
        {
            return id;
        }

        return id + " / " + name;
    }
}
