using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Navigation;

/// <summary>
/// Permission-gated content navigation. Unauthorized targets are refused even if a caller
/// invokes navigation without going through the disabled nav button (AC-38.1).
/// </summary>
public sealed class ContentNavigator : IContentNavigator
{
    private readonly IAuthService _auth;
    private readonly IRegionNavigator _regions;

    public ContentNavigator(IAuthService auth, IRegionNavigator regions)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _regions = regions ?? throw new ArgumentNullException(nameof(regions));
    }

    public string? CurrentView { get; private set; }

    public bool CanNavigate(string viewName)
    {
        var item = NavigationCatalog.Find(viewName);
        return item is not null && _auth.HasPermission(item.RequiredPermission);
    }

    public bool Navigate(string viewName)
    {
        if (!CanNavigate(viewName))
        {
            return false;
        }

        _regions.RequestNavigate(RegionNames.ContentRegion, viewName);
        CurrentView = viewName;
        return true;
    }

    public bool NavigateToDefault()
    {
        foreach (var item in NavigationCatalog.Items)
        {
            if (Navigate(item.ViewName))
            {
                return true;
            }
        }

        CurrentView = null;
        return false;
    }

    public void Clear()
    {
        _regions.Clear(RegionNames.ContentRegion);
        CurrentView = null;
    }
}
