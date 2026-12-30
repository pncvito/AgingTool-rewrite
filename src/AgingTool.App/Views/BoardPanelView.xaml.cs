using System.Windows;
using System.Windows.Controls;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

public partial class BoardPanelView : UserControl
{
    public BoardPanelView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is BoardPanelViewModel viewModel)
        {
            viewModel.OnViewLoaded();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is BoardPanelViewModel viewModel)
        {
            viewModel.OnViewUnloaded();
        }
    }
}
