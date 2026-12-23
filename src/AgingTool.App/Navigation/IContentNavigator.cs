namespace AgingTool.App.Navigation;

/// <summary>Navigates the shell content region after permission checks.</summary>
public interface IContentNavigator
{
    string? CurrentView { get; }

    bool CanNavigate(string viewName);

    bool Navigate(string viewName);

    bool NavigateToDefault();

    /// <summary>Clears <c>ContentRegion</c> after logout, idle lock, or switch user.</summary>
    void Clear();
}
