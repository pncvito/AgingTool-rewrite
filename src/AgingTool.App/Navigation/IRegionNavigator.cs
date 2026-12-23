namespace AgingTool.App.Navigation;

/// <summary>Thin wrapper over Prism <c>IRegionManager.RequestNavigate</c> so ViewModels stay testable.</summary>
public interface IRegionNavigator
{
    void RequestNavigate(string regionName, string viewName);

    /// <summary>Removes every view from the region. Used when signing out so ContentRegion is empty.</summary>
    void Clear(string regionName);
}
