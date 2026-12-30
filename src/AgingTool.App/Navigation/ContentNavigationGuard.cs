using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Navigation;

/// <summary>
/// Shared permission check for shell navigation and Prism
/// <c>IConfirmNavigationRequest</c>. Direct <c>RequestNavigate</c> calls
/// cannot open a page the current role is not allowed to enter (AC-38.1).
/// </summary>
public static class ContentNavigationGuard
{
    public static bool Allows(IAuthService auth, string viewName)
    {
        ArgumentNullException.ThrowIfNull(auth);
        var item = NavigationCatalog.Find(viewName);
        return item is not null && auth.HasPermission(item.RequiredPermission);
    }

    public static void Confirm(IAuthService auth, string viewName, Action<bool> continuationCallback)
    {
        ArgumentNullException.ThrowIfNull(continuationCallback);
        continuationCallback(Allows(auth, viewName));
    }
}
