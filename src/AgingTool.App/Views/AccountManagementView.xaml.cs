using System.Windows;
using System.Windows.Controls;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

public partial class AccountManagementView : UserControl
{
    private readonly AccountPasswordInputBinder _binder;
    private bool _syncingPassword;

    public AccountManagementView()
    {
        InitializeComponent();
        _binder = new AccountPasswordInputBinder(SyncPasswordBoxes);
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachFromDataContext();
        ClearPasswordBoxes();
        SyncPasswordBoxes();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _binder.Detach();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        AttachFromDataContext();

    private void AttachFromDataContext() =>
        _binder.Attach(DataContext as AccountManagementViewModel);

    private void OnCurrentPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(CurrentPasswordInput, _binder.PushCurrentPassword);

    private void OnNewPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(NewPasswordInput, _binder.PushNewPassword);

    private void OnConfirmNewPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(ConfirmNewPasswordInput, _binder.PushConfirmNewPassword);

    private void OnNewUserPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(NewUserPasswordInput, _binder.PushNewUserPassword);

    private void OnResetPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(ResetPasswordInput, _binder.PushResetPassword);

    private void PushPassword(PasswordBox box, Action<string> assign)
    {
        if (_syncingPassword)
        {
            return;
        }

        assign(box.Password);
    }

    private void SyncPasswordBoxes()
    {
        var viewModel = _binder.ViewModel;
        if (viewModel is null)
        {
            return;
        }

        _syncingPassword = true;
        try
        {
            SetPassword(CurrentPasswordInput, viewModel.CurrentPassword);
            SetPassword(NewPasswordInput, viewModel.NewPassword);
            SetPassword(ConfirmNewPasswordInput, viewModel.ConfirmNewPassword);
            SetPassword(NewUserPasswordInput, viewModel.NewUserPassword);
            SetPassword(ResetPasswordInput, viewModel.ResetPassword);
        }
        finally
        {
            _syncingPassword = false;
        }
    }

    private void ClearPasswordBoxes()
    {
        _syncingPassword = true;
        try
        {
            SetPassword(CurrentPasswordInput, "");
            SetPassword(NewPasswordInput, "");
            SetPassword(ConfirmNewPasswordInput, "");
            SetPassword(NewUserPasswordInput, "");
            SetPassword(ResetPasswordInput, "");
        }
        finally
        {
            _syncingPassword = false;
        }
    }

    private static void SetPassword(PasswordBox box, string password)
    {
        if (box.Password != password)
        {
            box.Password = password;
        }
    }
}
