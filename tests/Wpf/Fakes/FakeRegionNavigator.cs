using AgingTool.App.Navigation;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeRegionNavigator : IRegionNavigator
{
    public List<(string Region, string View)> Requests { get; } = [];

    public List<string> ClearedRegions { get; } = [];

    public bool NextNavigateResult { get; set; } = true;

    public bool RequestNavigate(string regionName, string viewName)
    {
        if (!NextNavigateResult)
        {
            return false;
        }

        Requests.Add((regionName, viewName));
        return true;
    }

    public void Clear(string regionName) => ClearedRegions.Add(regionName);
}
