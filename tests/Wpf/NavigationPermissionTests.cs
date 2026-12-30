using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class NavigationPermissionTests
{
    [Fact]
    public void Catalog_matches_spec_nav_titles_and_permissions()
    {
        Assert.Equal(
            ["运行监控", "手动调试", "老化配置", "历史记录", "操作日志", "账号管理"],
            NavigationCatalog.Items.Select(item => item.Title));
        Assert.Equal(Permission.ManualDebug, NavigationCatalog.Find(ViewNames.Debug)!.RequiredPermission);
        Assert.Equal(Permission.EditRecipe, NavigationCatalog.Find(ViewNames.Recipe)!.RequiredPermission);
        Assert.True(NavigationCatalog.Find(ViewNames.Accounts)!.IsFooter);
        Assert.Equal(
            [RegionNames.ContentRegion, RegionNames.BoardPanelRegion, RegionNames.AlarmPanelRegion],
            new[] { "ContentRegion", "BoardPanelRegion", "AlarmPanelRegion" });
    }

    [Theory]
    [InlineData(UserRole.Operator, ViewNames.Monitor, true)]
    [InlineData(UserRole.Operator, ViewNames.History, true)]
    [InlineData(UserRole.Operator, ViewNames.Audit, true)]
    [InlineData(UserRole.Operator, ViewNames.Accounts, true)]
    [InlineData(UserRole.Operator, ViewNames.Debug, false)]
    [InlineData(UserRole.Operator, ViewNames.Recipe, false)]
    [InlineData(UserRole.Engineer, ViewNames.Debug, true)]
    [InlineData(UserRole.Engineer, ViewNames.Recipe, true)]
    [InlineData(UserRole.Admin, ViewNames.Debug, true)]
    [InlineData(UserRole.Admin, ViewNames.Recipe, true)]
    public void Content_navigator_enforces_role_permissions(UserRole role, string viewName, bool allowed)
    {
        var auth = new FakeAuthService();
        auth.SignIn("user", role);
        var regions = new FakeRegionNavigator();
        var navigator = new ContentNavigator(auth, regions);

        Assert.Equal(allowed, navigator.CanNavigate(viewName));
        Assert.Equal(allowed, navigator.Navigate(viewName));
        if (allowed)
        {
            Assert.Equal(viewName, navigator.CurrentView);
            Assert.Contains(regions.Requests, request => request is { Region: RegionNames.ContentRegion, View: var view } && view == viewName);
        }
        else
        {
            Assert.Null(navigator.CurrentView);
            Assert.Empty(regions.Requests);
        }
    }

    [Fact]
    public void Operator_nav_items_for_debug_and_recipe_are_disabled()
    {
        var vm = CreateShell(UserRole.Operator);

        Assert.False(Item(vm, ViewNames.Debug).IsEnabled);
        Assert.False(Item(vm, ViewNames.Recipe).IsEnabled);
        Assert.True(Item(vm, ViewNames.Monitor).IsEnabled);
        Assert.False(vm.NavigateCommand.CanExecute(Item(vm, ViewNames.Debug)));
        Assert.False(vm.NavigateCommand.CanExecute(Item(vm, ViewNames.Recipe)));
        Assert.Equal("操作员", vm.RoleText);
        Assert.Equal("op（操作员）", vm.UserDisplay);
    }

    [Fact]
    public void Engineer_can_open_debug_and_recipe_but_role_is_chinese()
    {
        var vm = CreateShell(UserRole.Engineer);

        Assert.True(Item(vm, ViewNames.Debug).IsEnabled);
        Assert.True(Item(vm, ViewNames.Recipe).IsEnabled);
        Assert.Equal("工程师", vm.RoleText);
        vm.NavigateCommand.Execute(Item(vm, ViewNames.Debug));
        Assert.True(Item(vm, ViewNames.Debug).IsSelected);
    }

    [Fact]
    public void Admin_role_label_is_chinese()
    {
        var vm = CreateShell(UserRole.Admin);
        Assert.Equal("管理员", vm.RoleText);
        Assert.Equal("admin（管理员）", vm.UserDisplay);
        Assert.True(Item(vm, ViewNames.Debug).IsEnabled);
        Assert.True(Item(vm, ViewNames.Recipe).IsEnabled);
        Assert.True(Item(vm, ViewNames.Accounts).IsEnabled);
    }

    [Theory]
    [InlineData(UserRole.Engineer)]
    [InlineData(UserRole.Admin)]
    public void Engineer_and_admin_can_open_every_content_page(UserRole role)
    {
        var auth = new FakeAuthService();
        auth.SignIn(role == UserRole.Admin ? "admin" : "eng", role);
        var navigator = new ContentNavigator(auth, new FakeRegionNavigator());

        Assert.All(NavigationCatalog.Items, item => Assert.True(navigator.CanNavigate(item.ViewName)));
        Assert.All(NavigationCatalog.Items, item => Assert.True(ContentNavigationGuard.Allows(auth, item.ViewName)));
    }

    [Fact]
    public void Direct_navigation_guard_blocks_operator_from_debug_and_recipe()
    {
        var auth = new FakeAuthService();
        auth.SignIn("op", UserRole.Operator);

        Assert.False(ContentNavigationGuard.Allows(auth, ViewNames.Debug));
        Assert.False(ContentNavigationGuard.Allows(auth, ViewNames.Recipe));
        Assert.True(ContentNavigationGuard.Allows(auth, ViewNames.Monitor));
        Assert.True(ContentNavigationGuard.Allows(auth, ViewNames.History));
        Assert.True(ContentNavigationGuard.Allows(auth, ViewNames.OperationLog));
        Assert.True(ContentNavigationGuard.Allows(auth, ViewNames.Accounts));
        Assert.False(ContentNavigationGuard.Allows(auth, ViewNames.BoardPanel));
    }

    [Fact]
    public void Unauthorized_navigate_command_does_not_change_page()
    {
        var auth = new FakeAuthService();
        auth.SignIn("op", UserRole.Operator);
        var regions = new FakeRegionNavigator();
        var navigator = new ContentNavigator(auth, regions);
        var toasts = new ToastService();
        var vm = new MainWindowViewModel(auth, navigator, new RecordingDialogs(), toasts, new ToastHostViewModel(toasts));

        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
        vm.NavigateCommand.Execute(Item(vm, ViewNames.Debug));
        Assert.Equal(ViewNames.Monitor, navigator.CurrentView);
        Assert.DoesNotContain(regions.Requests, request => request.View == ViewNames.Debug);
    }

    [Fact]
    public void Signed_out_user_cannot_navigate()
    {
        var auth = new FakeAuthService();
        var navigator = new ContentNavigator(auth, new FakeRegionNavigator());
        Assert.False(navigator.NavigateToDefault());
        Assert.All(NavigationCatalog.Items, item => Assert.False(navigator.CanNavigate(item.ViewName)));
    }

    [Fact]
    public void Sidebar_loader_requests_board_and_alarm_regions()
    {
        var regions = new FakeRegionNavigator();
        ShellRegionLoader.LoadSidebars(regions);
        Assert.Equal(
            [
                (RegionNames.BoardPanelRegion, ViewNames.BoardPanel),
                (RegionNames.AlarmPanelRegion, ViewNames.AlarmPanel),
            ],
            regions.Requests);
    }

    private static MainWindowViewModel CreateShell(UserRole role)
    {
        var auth = new FakeAuthService();
        auth.SignIn(role == UserRole.Admin ? "admin" : role == UserRole.Engineer ? "eng" : "op", role);
        var navigator = new ContentNavigator(auth, new FakeRegionNavigator());
        var toasts = new ToastService();
        return new MainWindowViewModel(auth, navigator, new RecordingDialogs(), toasts, new ToastHostViewModel(toasts));
    }

    private static NavItemViewModel Item(MainWindowViewModel vm, string viewName) =>
        vm.NavItems.Single(item => item.ViewName == viewName);
}
