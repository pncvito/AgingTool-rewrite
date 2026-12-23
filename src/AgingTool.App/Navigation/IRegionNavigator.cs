namespace AgingTool.App.Navigation;

/// <summary>Thin wrapper over Prism <c>IRegionManager.RequestNavigate</c> so ViewModels stay testable.</summary>
public interface IRegionNavigator
{
    void RequestNavigate(string regionName, string viewName);
}
