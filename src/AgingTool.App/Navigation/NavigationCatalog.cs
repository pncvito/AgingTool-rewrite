using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Navigation;

/// <summary>
/// Left navigation from SPEC FR-38. Permission mapping follows SPEC §2:
/// monitor/history/accounts use <see cref="Permission.ViewStatus"/>,
/// debug uses <see cref="Permission.ManualDebug"/>,
/// recipe uses <see cref="Permission.EditRecipe"/>,
/// audit uses <see cref="Permission.ViewAuditLog"/>.
/// </summary>
public static class NavigationCatalog
{
    public static IReadOnlyList<NavItemDefinition> Items { get; } =
    [
        new("运行监控", ViewNames.Monitor, Permission.ViewStatus, IsFooter: false),
        new("手动调试", ViewNames.Debug, Permission.ManualDebug, IsFooter: false),
        new("老化配置", ViewNames.Recipe, Permission.EditRecipe, IsFooter: false),
        new("历史记录", ViewNames.History, Permission.ViewStatus, IsFooter: false),
        new("操作日志", ViewNames.OperationLog, Permission.ViewAuditLog, IsFooter: false),
        new("账号管理", ViewNames.Accounts, Permission.ViewStatus, IsFooter: true),
    ];

    public static NavItemDefinition? Find(string viewName) =>
        Items.FirstOrDefault(item => string.Equals(item.ViewName, viewName, StringComparison.Ordinal));
}
