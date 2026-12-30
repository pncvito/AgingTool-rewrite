using System.Windows;
using System.Windows.Controls;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

public partial class AlarmPanelView : UserControl
{
    public AlarmPanelView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AlarmPanelViewModel viewModel)
        {
            viewModel.OnViewLoaded();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AlarmPanelViewModel viewModel)
        {
            viewModel.OnViewUnloaded();
        }
    }
}
