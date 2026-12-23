using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

public partial class AccountManagementView : UserControl
{
    private AccountManagementViewModel? _viewModel;
    private bool _syncingPassword;

    public AccountManagementView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Unloaded += (_, _) => DetachViewModel();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachViewModel();
        _viewModel = e.NewValue as AccountManagementViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        SyncPasswordBoxes();
    }

    private void DetachViewModel()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnCurrentPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(CurrentPasswordInput, value =>
        {
            if (_viewModel is not null)
            {
                _viewModel.CurrentPassword = value;
            }
        });

    private void OnNewPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(NewPasswordInput, value =>
        {
            if (_viewModel is not null)
            {
                _viewModel.NewPassword = value;
            }
        });

    private void OnConfirmNewPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(ConfirmNewPasswordInput, value =>
        {
            if (_viewModel is not null)
            {
                _viewModel.ConfirmNewPassword = value;
            }
        });

    private void OnNewUserPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(NewUserPasswordInput, value =>
        {
            if (_viewModel is not null)
            {
                _viewModel.NewUserPassword = value;
            }
        });

    private void OnResetPasswordChanged(object sender, RoutedEventArgs e) =>
        PushPassword(ResetPasswordInput, value =>
        {
            if (_viewModel is not null)
            {
                _viewModel.ResetPassword = value;
            }
        });

    private void PushPassword(PasswordBox box, Action<string> assign)
    {
        if (_syncingPassword)
        {
            return;
        }

        assign(box.Password);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AccountManagementViewModel.CurrentPassword)
            or nameof(AccountManagementViewModel.NewPassword)
            or nameof(AccountManagementViewModel.ConfirmNewPassword)
            or nameof(AccountManagementViewModel.NewUserPassword)
            or nameof(AccountManagementViewModel.ResetPassword)
            or null)
        {
            SyncPasswordBoxes();
        }
    }

    private void SyncPasswordBoxes()
    {
        if (_viewModel is null)
        {
            return;
        }

        _syncingPassword = true;
        try
        {
            SetPassword(CurrentPasswordInput, _viewModel.CurrentPassword);
            SetPassword(NewPasswordInput, _viewModel.NewPassword);
            SetPassword(ConfirmNewPasswordInput, _viewModel.ConfirmNewPassword);
            SetPassword(NewUserPasswordInput, _viewModel.NewUserPassword);
            SetPassword(ResetPasswordInput, _viewModel.ResetPassword);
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
