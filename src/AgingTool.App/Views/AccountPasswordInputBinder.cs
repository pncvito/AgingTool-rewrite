using System.ComponentModel;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

/// <summary>
/// Attaches password-box sync to <see cref="AccountManagementViewModel"/>.
/// Prism reuses the account page in <c>ContentRegion</c>, so attach must be
/// idempotent and must run again after <c>Unloaded</c>.
/// </summary>
internal sealed class AccountPasswordInputBinder
{
    private readonly Action _syncFromViewModel;
    private AccountManagementViewModel? _viewModel;

    public AccountPasswordInputBinder(Action syncFromViewModel)
    {
        _syncFromViewModel = syncFromViewModel ?? throw new ArgumentNullException(nameof(syncFromViewModel));
    }

    public AccountManagementViewModel? ViewModel => _viewModel;

    public bool IsAttached => _viewModel is not null;

    public int AttachCount { get; private set; }

    public void Attach(AccountManagementViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
        {
            if (_viewModel is not null)
            {
                _syncFromViewModel();
            }

            return;
        }

        Detach();
        _viewModel = viewModel;
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        AttachCount++;
        _syncFromViewModel();
    }

    public void Detach()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    public void PushCurrentPassword(string password) => Assign(vm => vm.CurrentPassword = password);

    public void PushNewPassword(string password) => Assign(vm => vm.NewPassword = password);

    public void PushConfirmNewPassword(string password) => Assign(vm => vm.ConfirmNewPassword = password);

    public void PushNewUserPassword(string password) => Assign(vm => vm.NewUserPassword = password);

    public void PushResetPassword(string password) => Assign(vm => vm.ResetPassword = password);

    private void Assign(Action<AccountManagementViewModel> assign)
    {
        if (_viewModel is null)
        {
            return;
        }

        assign(_viewModel);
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
            _syncFromViewModel();
        }
    }
}
