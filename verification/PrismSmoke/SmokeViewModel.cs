using Prism.Regions;

namespace AgingTool.Verification.PrismSmoke;

public sealed class SmokeViewModel : INavigationAware
{
    public static bool NavigatedTo { get; private set; }

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        NavigatedTo = navigationContext is not null;
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
    }
}
