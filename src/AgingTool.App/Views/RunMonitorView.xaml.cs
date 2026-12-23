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

    private void OnLineStationLostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is RunMonitorViewModel viewModel)
        {
            viewModel.SaveLineStationCommand.Execute();
        }
    }
}
