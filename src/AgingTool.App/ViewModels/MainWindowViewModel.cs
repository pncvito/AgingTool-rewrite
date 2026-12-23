using System.Collections.ObjectModel;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Auth;
using Prism.Commands;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

public sealed class MainWindowViewModel : BindableBase
{
    private readonly IAuthService _auth;
    private readonly IContentNavigator _navigator;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly Action<Action> _dispatch;
    private readonly Action _currentChangedHandler;
    private string _userDisplay = Navigation.RoleDisplay.SignedOut;
    private string _roleText = Navigation.RoleDisplay.SignedOut;
    private string _boardStatusText = "未连接";
    private bool _switchBusy;

    public MainWindowViewModel(
        IAuthService auth,
        IContentNavigator navigator,
        IDialogs dialogs,
        IToastService toasts,
        ToastHostViewModel toastHost,
        Action<Action>? dispatch = null)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        ToastHost = toastHost ?? throw new ArgumentNullException(nameof(toastHost));
        _dispatch = dispatch ?? (action => action());

        foreach (var definition in NavigationCatalog.Items)
        {
            var item = new NavItemViewModel(definition);
            if (definition.IsFooter)
            {
                FooterNavItems.Add(item);
            }
            else
            {
                PrimaryNavItems.Add(item);
            }

            NavItems.Add(item);
        }

        NavigateCommand = new DelegateCommand<NavItemViewModel>(Navigate, CanNavigate);
        SwitchUserCommand = new DelegateCommand(ExecuteSwitchUser, CanSwitchUser);

        _currentChangedHandler = OnCurrentChanged;
        _auth.CurrentChanged += _currentChangedHandler;
        RefreshFromAuth();
    }

    public ObservableCollection<NavItemViewModel> NavItems { get; } = [];

    public ObservableCollection<NavItemViewModel> PrimaryNavItems { get; } = [];

    public ObservableCollection<NavItemViewModel> FooterNavItems { get; } = [];

    public ToastHostViewModel ToastHost { get; }

    public DelegateCommand<NavItemViewModel> NavigateCommand { get; }

    public DelegateCommand SwitchUserCommand { get; }

    public string UserDisplay
    {
        get => _userDisplay;
        private set => SetProperty(ref _userDisplay, value);
    }

    public string RoleText
    {
        get => _roleText;
        private set => SetProperty(ref _roleText, value);
    }

    public string BoardStatusText
    {
        get => _boardStatusText;
        private set => SetProperty(ref _boardStatusText, value);
    }

    public void RefreshFromAuth()
    {
        var current = _auth.Current;
        UserDisplay = Navigation.RoleDisplay.FormatUser(current);
        RoleText = current is null
            ? Navigation.RoleDisplay.SignedOut
            : Navigation.RoleDisplay.ToChinese(current.Role);

        foreach (var item in NavItems)
        {
            item.IsEnabled = _auth.HasPermission(item.Definition.RequiredPermission);
        }

        NavigateCommand.RaiseCanExecuteChanged();
        SwitchUserCommand.RaiseCanExecuteChanged();

        if (_navigator.CurrentView is string currentView && !_navigator.CanNavigate(currentView))
        {
            _navigator.NavigateToDefault();
        }
        else if (_navigator.CurrentView is null)
        {
            _navigator.NavigateToDefault();
        }

        SyncSelection();
    }

    private bool CanNavigate(NavItemViewModel? item) =>
        item is not null && item.IsEnabled && _navigator.CanNavigate(item.ViewName);

    private void Navigate(NavItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (!_navigator.Navigate(item.ViewName))
        {
            _toasts.Show("当前账号无权进入该页面。", ToastKind.Warning);
            RefreshFromAuth();
            return;
        }

        SyncSelection();
    }

    private bool CanSwitchUser() => !_switchBusy && _auth.Current is not null;

    private void ExecuteSwitchUser()
    {
        _ = SwitchUserAsync();
    }

    /// <summary>
    /// Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).
    /// Login window itself is T19; this only signs the current user out.
    /// </summary>
    private async Task SwitchUserAsync()
    {
        if (_switchBusy)
        {
            return;
        }

        _switchBusy = true;
        SwitchUserCommand.RaiseCanExecuteChanged();
        try
        {
            if (!_dialogs.Confirm("确定要切换用户吗？"))
            {
                return;
            }

            await _auth.LogoutAsync().ConfigureAwait(true);
            _toasts.Show("已退出当前用户。", ToastKind.Info);
        }
        catch (Exception ex)
        {
            _dialogs.Inform("切换用户失败：" + ex.Message);
        }
        finally
        {
            _switchBusy = false;
            SwitchUserCommand.RaiseCanExecuteChanged();
            RefreshFromAuth();
        }
    }

    private void OnCurrentChanged() => _dispatch(RefreshFromAuth);

    private void SyncSelection()
    {
        foreach (var item in NavItems)
        {
            item.IsSelected = string.Equals(item.ViewName, _navigator.CurrentView, StringComparison.Ordinal);
        }
    }
}
