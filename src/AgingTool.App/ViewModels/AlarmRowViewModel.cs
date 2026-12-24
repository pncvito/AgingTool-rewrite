using System.Globalization;
using AgingTool.Shared.Contracts.Alarm;

namespace AgingTool.App.ViewModels;

/// <summary>One active alarm row. Timestamp is shown in local time.</summary>
public sealed class AlarmRowViewModel
{
    public AlarmRowViewModel(AlarmInfo alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);
        Code = alarm.Code;
        Severity = alarm.Severity;
        Message = alarm.Message ?? "";
        RaisedAt = alarm.RaisedAt;
        CodeText = ((int)alarm.Code).ToString(CultureInfo.InvariantCulture);
        SeverityText = FormatSeverity(alarm.Severity);
        TimeText = FormatLocalTime(alarm.RaisedAt);
        IsCritical = alarm.Severity == AlarmSeverity.Critical;
        IsError = alarm.Severity == AlarmSeverity.Error;
        IsWarning = alarm.Severity == AlarmSeverity.Warning;
        IsSevere = alarm.Severity >= AlarmSeverity.Error;
    }

    public AlarmCode Code { get; }

    public AlarmSeverity Severity { get; }

    public string Message { get; }

    public DateTimeOffset RaisedAt { get; }

    public string CodeText { get; }

    public string SeverityText { get; }

    public string TimeText { get; }

    public bool IsCritical { get; }

    public bool IsError { get; }

    public bool IsWarning { get; }

    /// <summary>Error or Critical. The view marks these rows with the failure brush.</summary>
    public bool IsSevere { get; }

    internal static string FormatSeverity(AlarmSeverity severity) => severity switch
    {
        AlarmSeverity.Warning => "警告",
        AlarmSeverity.Error => "错误",
        AlarmSeverity.Critical => "严重",
        _ => severity.ToString(),
    };

    internal static string FormatLocalTime(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
