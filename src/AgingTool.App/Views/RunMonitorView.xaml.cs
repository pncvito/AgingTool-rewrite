using System.Windows;
using System.Windows.Controls;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

public partial class RunMonitorView : UserControl
{
    public RunMonitorView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is RunMonitorViewModel viewModel)
        {
            viewModel.OnViewLoaded();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is RunMonitorViewModel viewModel)
        {
            viewModel.OnViewUnloaded();
        }
    }

    private void OnLineStationLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        if (DataContext is RunMonitorViewModel viewModel)
        {
            viewModel.SaveLineStationCommand.Execute();
        }
    }
}
