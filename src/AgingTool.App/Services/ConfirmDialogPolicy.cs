namespace AgingTool.App.Services;

/// <summary>
/// Confirmation dialogs default to No (SPEC FR-39 / AC-39.1).
/// Enter and Escape both resolve to No so a stray keypress cannot run a dangerous action.
/// </summary>
public static class ConfirmDialogPolicy
{
    public const bool DefaultResult = false;

    public const string YesText = "是";

    public const string NoText = "否";

    public const string DefaultTitle = "确认";

    public static bool ResultFromEnterKey() => DefaultResult;

    public static bool ResultFromEscapeKey() => DefaultResult;
}
