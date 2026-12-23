using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AgingTool.App.ViewModels;
using MahApps.Metro.Controls;

namespace AgingTool.App.Views;

public partial class LoginWindow : MetroWindow
{
    private readonly DispatcherTimer _lockoutTimer;
    private LoginWindowViewModel? _viewModel;
    private bool _syncingPassword;

    public LoginWindow()
    {
        InitializeComponent();
        _lockoutTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lockoutTimer.Tick += (_, _) => _viewModel?.Tick();
        Loaded += (_, _) => _lockoutTimer.Start();
        Closed += (_, _) => _lockoutTimer.Stop();
    }

    public void AttachViewModel(LoginWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        SyncPasswordBox();
    }

    public void ResetInputs()
    {
        _viewModel?.Reset();
        SyncPasswordBox();
        PasswordInput.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword || _viewModel is null)
        {
            return;
        }

        _viewModel.Password = PasswordInput.Password;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LoginWindowViewModel.Password) or null)
        {
            SyncPasswordBox();
        }
    }

    private void SyncPasswordBox()
    {
        if (_viewModel is null)
        {
            return;
        }

        if (PasswordInput.Password == _viewModel.Password)
        {
            return;
        }

        _syncingPassword = true;
        try
        {
            PasswordInput.Password = _viewModel.Password;
        }
        finally
        {
            _syncingPassword = false;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.F8)
        {
            return;
        }

        const ModifierKeys required = ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt;
        if (Keyboard.Modifiers != required)
        {
            return;
        }

        _viewModel?.MaintenanceLoginCommand.Execute();
        e.Handled = true;
    }
}
