using AgingTool.Shared.Contracts.Auth;
using Prism.Regions;

namespace AgingTool.App.Navigation;

public sealed class PrismRegionNavigator : IRegionNavigator
{
    private readonly IRegionManager _regionManager;
    private readonly IAuthService _auth;

    public PrismRegionNavigator(IRegionManager regionManager, IAuthService auth)
    {
        _regionManager = regionManager ?? throw new ArgumentNullException(nameof(regionManager));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
    }

    public bool RequestNavigate(string regionName, string viewName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(regionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewName);

        // Guard the destination here. Prism ConfirmNavigationRequest is invoked
        // on the currently active view, and not at all when the region is empty.
        if (!ContentNavigationGuard.AllowsRegionTarget(_auth, regionName, viewName))
        {
            return false;
        }

        _regionManager.RequestNavigate(regionName, viewName);
        return true;
    }

    public void Clear(string regionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(regionName);
        if (!_regionManager.Regions.ContainsRegionWithName(regionName))
        {
            return;
        }

        var region = _regionManager.Regions[regionName];
        // Prism 8 RemoveAll() does not call INavigationAware.OnNavigatedFrom or Dispose.
        // Idle lock and user switch must stop page timers and EventAggregator subscriptions.
        foreach (var view in SnapshotViews(region))
        {
            ReleaseView(view);
        }

        region.RemoveAll();
    }

    private static List<object> SnapshotViews(IRegion region)
    {
        var views = new List<object>();
        foreach (var view in region.Views)
        {
            if (view is not null && !views.Contains(view))
            {
                views.Add(view);
            }
        }

        foreach (var view in region.ActiveViews)
        {
            if (view is not null && !views.Contains(view))
            {
                views.Add(view);
            }
        }

        return views;
    }

    private static void ReleaseView(object view)
    {
        NotifyNavigatedFrom(view);
        DisposeIfNeeded(view);

        var dataContext = ReadDataContext(view);
        if (dataContext is not null && !ReferenceEquals(dataContext, view))
        {
            NotifyNavigatedFrom(dataContext);
            DisposeIfNeeded(dataContext);
        }
    }

    private static object? ReadDataContext(object view)
    {
        var property = view.GetType().GetProperty("DataContext");
        return property?.GetValue(view);
    }

    private static void NotifyNavigatedFrom(object target)
    {
        if (target is not INavigationAware aware)
        {
            return;
        }

        try
        {
            aware.OnNavigatedFrom(null!);
        }
        catch (Exception)
        {
            // Clearing the region for logout must continue even if one page fails to leave.
        }
    }

    private static void DisposeIfNeeded(object target)
    {
        if (target is not IDisposable disposable)
        {
            return;
        }

        try
        {
            disposable.Dispose();
        }
        catch (Exception)
        {
            // Clearing the region for logout must continue even if one page fails to dispose.
        }
    }
}
