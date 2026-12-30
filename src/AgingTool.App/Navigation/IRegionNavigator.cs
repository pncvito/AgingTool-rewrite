namespace AgingTool.App.Navigation;

/// <summary>Thin wrapper over Prism <c>IRegionManager.RequestNavigate</c> so ViewModels stay testable.</summary>
public interface IRegionNavigator
{
    /// <summary>
    /// Requests navigation and returns whether the request was accepted.
    /// Content-region targets the current role cannot open return <c>false</c>
    /// and do not change the region.
    /// </summary>
    bool RequestNavigate(string regionName, string viewName);

    /// <summary>Removes every view from the region. Used when signing out so ContentRegion is empty.</summary>
    void Clear(string regionName);
}
