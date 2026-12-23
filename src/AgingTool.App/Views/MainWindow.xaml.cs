using System.Windows.Threading;
using AgingTool.App.ViewModels;
using MahApps.Metro.Controls;

namespace AgingTool.App.Views;

public partial class MainWindow : MetroWindow
{
    private readonly DispatcherTimer _toastTimer;

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _toastTimer.Tick += (_, _) => viewModel.ToastHost.Tick();
        Loaded += (_, _) => _toastTimer.Start();
        Closed += (_, _) => _toastTimer.Stop();
    }
}
