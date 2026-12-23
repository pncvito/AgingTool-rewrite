using AgingTool.App.Navigation;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeRegionNavigator : IRegionNavigator
{
    public List<(string Region, string View)> Requests { get; } = [];

    public void RequestNavigate(string regionName, string viewName) =>
        Requests.Add((regionName, viewName));
}
