using AgingTool.App.Navigation;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

public sealed class NavItemViewModel : BindableBase
{
    private bool _isEnabled;
    private bool _isSelected;

    public NavItemViewModel(NavItemDefinition definition)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
    }

    public NavItemDefinition Definition { get; }

    public string Title => Definition.Title;

    public string ViewName => Definition.ViewName;

    public bool IsFooter => Definition.IsFooter;

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
