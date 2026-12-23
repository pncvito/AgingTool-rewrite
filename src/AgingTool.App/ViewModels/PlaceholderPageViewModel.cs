using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>Shell placeholder for a business page that lands in T20–T25.</summary>
public abstract class PlaceholderPageViewModel : BindableBase, INavigationAware
{
    protected PlaceholderPageViewModel(string title, string detail)
    {
        Title = title;
        Detail = detail;
    }

    public string Title { get; }

    public string Detail { get; }

    public bool IsActive { get; private set; }

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
    }
}
