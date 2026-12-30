using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Navigation;

/// <summary>
/// Permission check for content-region destinations. Prism 8
/// <c>ConfirmNavigationRequest</c> runs on the active view, not the target,
/// and is skipped when the region is empty, so the production navigator
/// applies this guard to the requested view name (AC-38.1).
/// </summary>
public static class ContentNavigationGuard
{
    public static bool Allows(IAuthService auth, string viewName)
    {
        ArgumentNullException.ThrowIfNull(auth);
        var item = NavigationCatalog.Find(viewName);
        return item is not null && auth.HasPermission(item.RequiredPermission);
    }

    /// <summary>
    /// Content pages require the catalog permission. Sidebar views are not
    /// content destinations and stay reachable for every signed-in session.
    /// </summary>
    public static bool AllowsRegionTarget(IAuthService auth, string regionName, string viewName)
    {
        ArgumentNullException.ThrowIfNull(auth);
        if (!string.Equals(regionName, RegionNames.ContentRegion, StringComparison.Ordinal))
        {
            return true;
        }

        return Allows(auth, viewName);
    }
}
