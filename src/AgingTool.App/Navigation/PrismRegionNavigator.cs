using Prism.Regions;

namespace AgingTool.App.Navigation;

public sealed class PrismRegionNavigator : IRegionNavigator
{
    private readonly IRegionManager _regionManager;

    public PrismRegionNavigator(IRegionManager regionManager)
    {
        _regionManager = regionManager ?? throw new ArgumentNullException(nameof(regionManager));
    }

    public void RequestNavigate(string regionName, string viewName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(regionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(viewName);
        _regionManager.RequestNavigate(regionName, viewName);
    }

    public void Clear(string regionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(regionName);
        if (!_regionManager.Regions.ContainsRegionWithName(regionName))
        {
            return;
        }

        _regionManager.Regions[regionName].RemoveAll();
    }
}
