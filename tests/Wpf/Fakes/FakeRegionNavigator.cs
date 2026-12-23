using AgingTool.App.Navigation;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeRegionNavigator : IRegionNavigator
{
    public List<(string Region, string View)> Requests { get; } = [];

    public List<string> ClearedRegions { get; } = [];

    public void RequestNavigate(string regionName, string viewName) =>
        Requests.Add((regionName, viewName));

    public void Clear(string regionName) => ClearedRegions.Add(regionName);
}
