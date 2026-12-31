using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Regions;

namespace AgingTool.Tests.Wpf;

public class AccountManagementViewModelTests
{
    [Fact]
    public async Task Self_password_change_succeeds_clears_inputs_and_shows_toast()
    {
        var harness = Harness.Create(UserRole.Operator, "op");
        harness.Auth.AddUser("op", "op-pass", UserRole.Operator);
        harness.ViewModel.CurrentPassword = "op-pass";
        harness.ViewModel.NewPassword = "op-next";
        harness.ViewModel.ConfirmNewPassword = "op-next";

        await harness.ViewModel.ChangePasswordAsync();

        Assert.Equal("", harness.ViewModel.CurrentPassword);
        Assert.Equal("", harness.ViewModel.NewPassword);
        Assert.Equal("", harness.ViewModel.ConfirmNewPassword);
        Assert.Equal("", harness.ViewModel.PasswordErrorText);
        Assert.Equal("op-next", harness.Auth.PasswordOf("op"));
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("密码已修改", StringComparison.Ordinal));
        Assert.True((await harness.Auth.LoginAsync("op", "op-next")).Success);
    }

    [Fact]
    public async Task Self_password_change_rejects_mismatched_confirmation()
    {
        var harness = Harness.Create(UserRole.Engineer, "eng");
        harness.Auth.AddUser("eng", "eng-pass", UserRole.Engineer);
        harness.ViewModel.CurrentPassword = "eng-pass";
        harness.ViewModel.NewPassword = "one";
        harness.ViewModel.ConfirmNewPassword = "two";

        await harness.ViewModel.ChangePasswordAsync();

        Assert.Equal(AccountManagementViewModel.PasswordMismatchMessage, harness.ViewModel.PasswordErrorText);
        Assert.Equal("eng-pass", harness.Auth.PasswordOf("eng"));
        Assert.Contains(harness.Toasts.Visible, item => item.Kind == ToastKind.Error);
        Assert.Equal("eng-pass", harness.ViewModel.CurrentPassword);
    }

    [Fact]
    public async Task Self_password_change_shows_the_auth_service_error_for_a_wrong_current_password()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.ViewModel.CurrentPassword = "wrong";
        harness.ViewModel.NewPassword = "next-secret";
        harness.ViewModel.ConfirmNewPassword = "next-secret";

        await harness.ViewModel.ChangePasswordAsync();

        Assert.Contains("原密码", harness.ViewModel.PasswordErrorText, StringComparison.Ordinal);
        Assert.Equal(AuthConstants.DefaultAdminPassword, harness.Auth.PasswordOf("admin"));
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("原密码", StringComparison.Ordinal));
        Assert.Equal("wrong", harness.ViewModel.CurrentPassword);
    }

    [Theory]
    [InlineData(UserRole.Operator, "op")]
    [InlineData(UserRole.Engineer, "eng")]
    public void Operator_and_engineer_cannot_see_or_run_admin_account_actions(UserRole role, string userName)
    {
        var harness = Harness.Create(role, userName);
        harness.Auth.AddUser(userName, "secret", role);
        harness.ViewModel.OnNavigatedTo(Navigate());

        Assert.False(harness.ViewModel.CanManageAccounts);
        Assert.Empty(harness.ViewModel.Accounts);
        Assert.False(harness.ViewModel.AddUserCommand.CanExecute());
        Assert.False(harness.ViewModel.DeleteUserCommand.CanExecute());
        Assert.False(harness.ViewModel.ResetPasswordCommand.CanExecute());
        Assert.True(harness.ViewModel.ChangePasswordCommand.CanExecute());
    }

    [Fact]
    public async Task Operator_add_delete_and_reset_are_rejected_even_if_invoked()
    {
        var harness = Harness.Create(UserRole.Operator, "op");
        harness.Auth.AddUser("op", "op-pass", UserRole.Operator);
        harness.ViewModel.NewUserName = "other";
        harness.ViewModel.NewUserPassword = "secret";

        await harness.ViewModel.AddUserAsync();
        await harness.ViewModel.DeleteUserAsync();
        await harness.ViewModel.ResetPasswordAsync();

        Assert.Contains("管理员", harness.ViewModel.AdminErrorText, StringComparison.Ordinal);
        Assert.DoesNotContain(harness.Auth.ListAccounts(), account => account.UserName == "other");
        Assert.Null(harness.Auth.PasswordOf("other"));
    }

    [Fact]
    public void Admin_navigation_loads_accounts_with_chinese_role_names()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.Auth.AddUser("op", "op-pass", UserRole.Operator);
        harness.Auth.AddUser("eng", "eng-pass", UserRole.Engineer);

        harness.ViewModel.OnNavigatedTo(Navigate());

        Assert.True(harness.ViewModel.CanManageAccounts);
        Assert.True(harness.ViewModel.IsActive);
        Assert.Contains(harness.ViewModel.Accounts, row => row.UserName == "admin" && row.RoleDisplay == "管理员");
        Assert.Contains(harness.ViewModel.Accounts, row => row.UserName == "op" && row.RoleDisplay == "操作员");
        Assert.Contains(harness.ViewModel.Accounts, row => row.UserName == "eng" && row.RoleDisplay == "工程师");
        Assert.All(harness.ViewModel.Accounts, row =>
        {
            Assert.Equal("启用", row.StatusText);
            Assert.Equal("未锁定", row.LockText);
        });
        Assert.Equal(["操作员", "工程师", "管理员"], harness.ViewModel.RoleOptions.Select(option => option.DisplayName));
    }

    [Fact]
    public async Task Admin_can_add_a_user_with_the_selected_chinese_role()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.NewUserName = "  LineOp  ";
        harness.ViewModel.NewUserPassword = "line-pass";
        harness.ViewModel.SelectedRoleOption = harness.ViewModel.RoleOptions.Single(option => option.Role == UserRole.Operator);

        await harness.ViewModel.AddUserAsync();

        Assert.Contains(harness.ViewModel.Accounts, row => row.UserName == "LineOp" && row.RoleDisplay == "操作员");
        Assert.Equal("line-pass", harness.Auth.PasswordOf("LineOp"));
        Assert.Equal("", harness.ViewModel.NewUserName);
        Assert.Equal("", harness.ViewModel.NewUserPassword);
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("账号已添加", StringComparison.Ordinal));
        Assert.True((await harness.Auth.LoginAsync("LineOp", "line-pass")).Success);
    }

    [Fact]
    public async Task Admin_delete_does_nothing_when_the_confirm_dialog_is_cancelled()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.Auth.AddUser("op", "op-pass", UserRole.Operator);
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.SelectedAccount = harness.ViewModel.Accounts.Single(row => row.UserName == "op");
        harness.Dialogs.NextConfirmResult = false;

        await harness.ViewModel.DeleteUserAsync();

        Assert.Contains("删除账号 op", Assert.Single(harness.Dialogs.Confirms), StringComparison.Ordinal);
        Assert.Contains(harness.ViewModel.Accounts, row => row.UserName == "op");
        Assert.Equal("op-pass", harness.Auth.PasswordOf("op"));
        Assert.Empty(harness.Toasts.Visible);
    }

    [Fact]
    public async Task Admin_delete_removes_the_user_after_confirm()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.Auth.AddUser("op", "op-pass", UserRole.Operator);
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.SelectedAccount = harness.ViewModel.Accounts.Single(row => row.UserName == "op");
        harness.Dialogs.NextConfirmResult = true;

        await harness.ViewModel.DeleteUserAsync();

        Assert.DoesNotContain(harness.ViewModel.Accounts, row => row.UserName == "op");
        Assert.Null(harness.Auth.PasswordOf("op"));
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("账号已删除", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Admin_cannot_delete_self_or_the_built_in_admin()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.SelectedAccount = harness.ViewModel.Accounts.Single(row => row.UserName == "admin");
        harness.Dialogs.NextConfirmResult = true;

        await harness.ViewModel.DeleteUserAsync();

        Assert.Contains("当前登录", harness.ViewModel.AdminErrorText, StringComparison.Ordinal);
        Assert.Empty(harness.Dialogs.Confirms);
        Assert.Contains(harness.Auth.ListAccounts(), account => account.UserName == "admin");

        harness.Auth.AddUser("lead", "lead-pass", UserRole.Admin);
        await harness.Auth.LogoutAsync();
        harness.Auth.SignIn("lead", UserRole.Admin);
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.SelectedAccount = harness.ViewModel.Accounts.Single(row => row.UserName == "admin");

        await harness.ViewModel.DeleteUserAsync();

        Assert.Contains("内置", harness.ViewModel.AdminErrorText, StringComparison.Ordinal);
        Assert.Contains(harness.Auth.ListAccounts(), account => account.UserName == "admin");
    }

    [Fact]
    public void Admin_cannot_delete_the_last_remaining_admin()
    {
        var harness = Harness.Create(UserRole.Admin, "lead");
        harness.ViewModel.OnNavigatedTo(Navigate());
        var extra = new AccountRowViewModel(new AccountInfo { UserName = "ghost-admin", Role = UserRole.Admin });
        harness.ViewModel.Accounts.Clear();
        harness.ViewModel.Accounts.Add(extra);

        Assert.False(harness.ViewModel.CanDelete(extra, out var lastAdminMessage));
        Assert.Contains("至少", lastAdminMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_reset_password_requires_confirm_and_then_accepts_the_new_password()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.Auth.AddUser("op", "old-pass", UserRole.Operator);
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.SelectedAccount = harness.ViewModel.Accounts.Single(row => row.UserName == "op");
        harness.ViewModel.ResetPassword = "new-pass";
        harness.Dialogs.NextConfirmResult = false;

        await harness.ViewModel.ResetPasswordAsync();

        Assert.Equal("old-pass", harness.Auth.PasswordOf("op"));
        Assert.Contains("重置账号 op", Assert.Single(harness.Dialogs.Confirms), StringComparison.Ordinal);

        harness.Dialogs.NextConfirmResult = true;
        await harness.ViewModel.ResetPasswordAsync();

        Assert.Equal("new-pass", harness.Auth.PasswordOf("op"));
        Assert.Equal("", harness.ViewModel.ResetPassword);
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("密码已重置", StringComparison.Ordinal));
        Assert.True((await harness.Auth.LoginAsync("op", "new-pass")).Success);
        Assert.False((await harness.Auth.LoginAsync("op", "old-pass")).Success);
    }

    [Fact]
    public void CurrentChanged_from_a_background_thread_marshals_through_the_dispatcher()
    {
        var uiThreadId = Environment.CurrentManagedThreadId;
        var marshalCalls = 0;
        var marshaledFromBackground = false;
        Exception? backgroundError = null;
        var auth = new FakeAuthService();
        auth.SignIn("admin", UserRole.Admin);
        var vm = new AccountManagementViewModel(
            auth,
            new RecordingDialogs(),
            new ToastService(),
            action =>
            {
                Interlocked.Increment(ref marshalCalls);
                if (Environment.CurrentManagedThreadId != uiThreadId)
                {
                    marshaledFromBackground = true;
                }

                action();
            });
        vm.OnNavigatedTo(Navigate());

        var worker = new Thread(() =>
        {
            try
            {
                auth.AddUser("op", "op-pass", UserRole.Operator);
                auth.SignIn("op", UserRole.Operator);
            }
            catch (Exception ex)
            {
                backgroundError = ex;
            }
        });
        worker.Start();
        worker.Join();

        Assert.Null(backgroundError);
        Assert.True(marshalCalls > 0);
        Assert.True(marshaledFromBackground);
        Assert.False(vm.CanManageAccounts);
        Assert.Empty(vm.Accounts);
        vm.Dispose();
    }

    [Fact]
    public void Navigating_away_unsubscribes_CurrentChanged_so_later_events_are_ignored()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.ViewModel.OnNavigatedTo(Navigate());
        Assert.True(harness.ViewModel.CanManageAccounts);
        Assert.NotEmpty(harness.ViewModel.Accounts);

        harness.ViewModel.OnNavigatedFrom(Navigate());
        harness.Auth.AddUser("op", "op-pass", UserRole.Operator);
        harness.Auth.SignIn("op", UserRole.Operator);

        Assert.True(harness.ViewModel.CanManageAccounts);
        Assert.NotEmpty(harness.ViewModel.Accounts);
        Assert.False(harness.ViewModel.IsActive);

        harness.ViewModel.OnNavigatedTo(Navigate());
        Assert.False(harness.ViewModel.CanManageAccounts);
        Assert.Empty(harness.ViewModel.Accounts);
        harness.ViewModel.Dispose();
    }

    [Fact]
    public async Task Account_list_reload_does_not_block_the_caller_when_the_store_is_slow()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Auth.ListAccountsHold = hold;
        var reload = harness.ViewModel.RefreshAccountsAsync();
        Assert.False(reload.IsCompleted);
        hold.TrySetResult();
        await reload;
        Assert.Contains(harness.ViewModel.Accounts, row => row.UserName == "admin");
    }

    [Fact]
    public async Task Stale_reload_does_not_refill_accounts_after_logout()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.ViewModel.OnNavigatedTo(Navigate());
        Assert.NotEmpty(harness.ViewModel.Accounts);

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Auth.ListAccountsHold = hold;
        harness.Auth.ListAccountsEntered = entered;
        var reload = harness.ViewModel.RefreshAccountsAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        harness.Auth.SignIn("op", UserRole.Operator);
        Assert.False(harness.ViewModel.CanManageAccounts);
        Assert.Empty(harness.ViewModel.Accounts);

        hold.TrySetResult();
        await reload;
        Assert.False(harness.ViewModel.CanManageAccounts);
        Assert.Empty(harness.ViewModel.Accounts);
    }

    [Fact]
    public void Dispose_unsubscribes_CurrentChanged()
    {
        var harness = Harness.Create(UserRole.Admin, "admin");
        harness.ViewModel.OnNavigatedTo(Navigate());
        harness.ViewModel.Dispose();

        harness.Auth.SignIn("op", UserRole.Operator);

        Assert.True(harness.ViewModel.CanManageAccounts);
        Assert.NotEmpty(harness.ViewModel.Accounts);
    }

    private static NavigationContext Navigate() =>
        new(null!, new Uri(ViewNames.Accounts, UriKind.Relative));

    private sealed class Harness
    {
        private Harness(
            FakeAuthService auth,
            RecordingDialogs dialogs,
            ToastService toasts,
            AccountManagementViewModel viewModel)
        {
            Auth = auth;
            Dialogs = dialogs;
            Toasts = toasts;
            ViewModel = viewModel;
        }

        public FakeAuthService Auth { get; }

        public RecordingDialogs Dialogs { get; }

        public ToastService Toasts { get; }

        public AccountManagementViewModel ViewModel { get; }

        public static Harness Create(UserRole role, string userName)
        {
            var auth = new FakeAuthService();
            if (role == UserRole.Admin && string.Equals(userName, AuthConstants.BuiltInAdmin, StringComparison.OrdinalIgnoreCase))
            {
                auth.SignIn(AuthConstants.BuiltInAdmin, UserRole.Admin);
            }
            else
            {
                auth.AddUser(userName, "secret", role);
                auth.SignIn(userName, role);
            }

            var dialogs = new RecordingDialogs();
            var toasts = new ToastService();
            var vm = new AccountManagementViewModel(auth, dialogs, toasts);
            return new Harness(auth, dialogs, toasts, vm);
        }
    }
}
