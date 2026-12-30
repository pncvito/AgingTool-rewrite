using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.App.Services;

/// <summary>标题栏与侧栏的板卡状态文案（SPEC §4.6、§5.2、§7.2）。</summary>
public static class BoardConnectionStatus
{
    public const string Connected = "已连接";
    public const string Connecting = "连接中";
    public const string Resetting = "复位中";
    public const string Disconnected = "未连接";
    public const string MissingSafetyInput = "安全输入缺失";

    public static string Format(MotionConnectionState state, string? safetyConfigWarning)
    {
        var label = state switch
        {
            MotionConnectionState.Connected => Connected,
            MotionConnectionState.Connecting => Connecting,
            MotionConnectionState.Resetting => Resetting,
            _ => Disconnected,
        };

        return IsMissingSafetyInput(safetyConfigWarning)
            ? label + "（" + MissingSafetyInput + "）"
            : label;
    }

    public static bool IsMissingSafetyInput(string? safetyConfigWarning) =>
        !string.IsNullOrWhiteSpace(safetyConfigWarning)
        && safetyConfigWarning.Contains(MissingSafetyInput, StringComparison.Ordinal);
}
