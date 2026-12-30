using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgingTool.App.ViewModels;

namespace AgingTool.App.Views;

public partial class DebugView : UserControl
{
    public DebugView()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is DebugViewModel viewModel)
        {
            viewModel.OnViewLoaded();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is DebugViewModel viewModel)
        {
            viewModel.OnViewUnloaded();
        }
    }

    private async void OnHandlePressed(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button button || button.Tag is not DebugHandleButtonViewModel handle)
        {
            return;
        }

        if (DataContext is not DebugViewModel viewModel)
        {
            return;
        }

        e.Handled = true;
        button.CaptureMouse();
        if (viewModel.IsJogMode)
        {
            await viewModel.JogPressAsync(handle);
            return;
        }

        await viewModel.HandleMoveAsync(handle);
    }

    private async void OnHandleReleased(object sender, MouseEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        if (button.IsMouseCaptured)
        {
            button.ReleaseMouseCapture();
        }

        if (DataContext is not DebugViewModel viewModel || !viewModel.IsJogMode)
        {
            return;
        }

        var handle = button.Tag as DebugHandleButtonViewModel;
        await viewModel.JogReleaseAsync(handle);
    }
}
