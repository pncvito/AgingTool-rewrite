using System.Windows.Threading;
using AgingTool.App.ViewModels;
using MahApps.Metro.Controls;

namespace AgingTool.App.Views;

public partial class MainWindow : MetroWindow
{
    private DispatcherTimer? _toastTimer;
    private MainWindowViewModel? _viewModel;

    /// <summary>
    /// Parameterless so Prism can create the shell before modules register <c>IAuthService</c>.
    /// The ViewModel is attached in <see cref="AttachViewModel"/> after <c>InitializeModules</c>.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    public void AttachViewModel(MainWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        if (_viewModel is not null)
        {
            throw new InvalidOperationException("主窗口 ViewModel 已经绑定。");
        }

        _viewModel = viewModel;
        DataContext = viewModel;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _toastTimer.Tick += (_, _) => viewModel.ToastHost.Tick();
        Loaded += OnLoaded;
        Closed += OnClosed;
        if (IsLoaded)
        {
            _toastTimer.Start();
        }
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) => _toastTimer?.Start();

    private void OnClosed(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        _viewModel?.Dispose();
    }
}
