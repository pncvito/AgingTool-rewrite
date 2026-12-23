using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.App.Views;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Tests.Wpf.Fakes;

namespace AgingTool.Tests.Wpf;

public class AccountManagementViewTests
{
    [Fact]
    public void View_xaml_has_self_password_change_and_admin_account_actions()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "AccountManagementView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("修改自己的密码", xaml, StringComparison.Ordinal);
        Assert.Contains("当前密码", xaml, StringComparison.Ordinal);
        Assert.Contains("确认新密码", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"修改密码\"", xaml, StringComparison.Ordinal);
        Assert.Contains("CanManageAccounts", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"添加用户\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"删除用户\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"重置密码\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"角色\"", xaml, StringComparison.Ordinal);
        Assert.Contains("RoleDisplay", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"启用状态\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"锁定状态\"", xaml, StringComparison.Ordinal);
        Assert.Contains("DisplayMemberPath=\"DisplayName\"", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "AccountsView.xaml")));
    }

    [Fact]
    public void View_model_uses_prism_bindable_base_and_delegate_commands()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "AccountManagementViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("ChangeOwnPasswordAsync", source, StringComparison.Ordinal);
        Assert.Contains("ListAccounts", source, StringComparison.Ordinal);
        Assert.Contains("ManageAccounts", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.Equal("AccountsView", ViewNames.Accounts);
    }

    [Fact]
    public void Shell_registers_account_management_for_content_region_navigation()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains(
            "RegisterForNavigation<AccountManagementView, AccountManagementViewModel>(ViewNames.Accounts)",
            registration,
            StringComparison.Ordinal);
        Assert.Contains("AccountManagementViewModel.DispatchToUi", registration, StringComparison.Ordinal);
        Assert.DoesNotContain("AccountsViewModel", registration, StringComparison.Ordinal);

        var catalog = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "NavigationCatalog.cs"));
        Assert.Contains("ViewNames.Accounts", catalog, StringComparison.Ordinal);
        Assert.Contains("账号管理", catalog, StringComparison.Ordinal);
    }

    [Fact]
    public void View_reattaches_password_sync_on_loaded_after_unload()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "AccountManagementView.xaml.cs"));
        Assert.Contains("Loaded += OnLoaded", source, StringComparison.Ordinal);
        Assert.Contains("Unloaded += OnUnloaded", source, StringComparison.Ordinal);
        Assert.Contains("AttachFromDataContext()", source, StringComparison.Ordinal);
        Assert.Contains("_binder.Detach()", source, StringComparison.Ordinal);
        Assert.Contains("ClearPasswordBoxes()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Password_binder_detach_then_reattach_restores_password_input()
    {
        var auth = new FakeAuthService();
        auth.SignIn("op", UserRole.Operator);
        var vm = new AccountManagementViewModel(auth, new RecordingDialogs(), new ToastService());
        var syncs = 0;
        var binder = new AccountPasswordInputBinder(() => syncs++);

        binder.Attach(vm);
        Assert.True(binder.IsAttached);
        binder.PushCurrentPassword("first-visit");
        binder.PushNewUserPassword("add-secret");
        binder.PushResetPassword("reset-secret");
        Assert.Equal("first-visit", vm.CurrentPassword);
        Assert.Equal("add-secret", vm.NewUserPassword);
        Assert.Equal("reset-secret", vm.ResetPassword);

        binder.Detach();
        Assert.False(binder.IsAttached);
        binder.PushCurrentPassword("lost-after-unload");
        binder.PushNewUserPassword("lost-add");
        binder.PushResetPassword("lost-reset");
        Assert.Equal("first-visit", vm.CurrentPassword);
        Assert.Equal("add-secret", vm.NewUserPassword);
        Assert.Equal("reset-secret", vm.ResetPassword);

        var syncsAfterDetach = syncs;
        vm.CurrentPassword = "";
        vm.NewUserPassword = "";
        vm.ResetPassword = "";
        Assert.Equal(syncsAfterDetach, syncs);

        binder.Attach(vm);
        Assert.True(binder.IsAttached);
        var attachCount = binder.AttachCount;
        binder.Attach(vm);
        Assert.Equal(attachCount, binder.AttachCount);

        binder.PushCurrentPassword("second-visit");
        binder.PushNewPassword("next");
        binder.PushConfirmNewPassword("next");
        binder.PushNewUserPassword("add-again");
        binder.PushResetPassword("reset-again");
        Assert.Equal("second-visit", vm.CurrentPassword);
        Assert.Equal("next", vm.NewPassword);
        Assert.Equal("next", vm.ConfirmNewPassword);
        Assert.Equal("add-again", vm.NewUserPassword);
        Assert.Equal("reset-again", vm.ResetPassword);
        Assert.True(syncs > syncsAfterDetach);
        vm.Dispose();
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgingTool.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("找不到 AgingTool.slnx。");
    }
}
