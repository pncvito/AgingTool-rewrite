namespace AgingTool.App.Navigation;

/// <summary>Navigation target names registered with Prism <c>RegisterForNavigation</c>.</summary>
public static class ViewNames
{
    public const string Monitor = "RunMonitorView";

    public const string Debug = "DebugView";

    public const string Recipe = "RecipeView";

    public const string History = "HistoryView";

    public const string OperationLog = "OperationLogView";

    /// <summary>Permission catalog alias for the operation-log page.</summary>
    public const string Audit = OperationLog;

    public const string Accounts = "AccountsView";

    public const string BoardPanel = "BoardPanelView";

    public const string AlarmPanel = "AlarmPanelView";
}
