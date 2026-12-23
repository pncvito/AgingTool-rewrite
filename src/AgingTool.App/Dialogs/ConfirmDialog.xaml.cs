using System.Windows;
using AgingTool.App.Services;
using MahApps.Metro.Controls;

namespace AgingTool.App.Dialogs;

public partial class ConfirmDialog : MetroWindow
{
    public ConfirmDialog(string title, string message)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        Confirmed = ConfirmDialogPolicy.DefaultResult;
        Loaded += (_, _) => NoButton.Focus();
    }

    public bool Confirmed { get; private set; }

    private void OnYes(object sender, RoutedEventArgs e)
    {
        Confirmed = true;
        DialogResult = true;
    }

    private void OnNo(object sender, RoutedEventArgs e)
    {
        Confirmed = ConfirmDialogPolicy.ResultFromEnterKey();
        DialogResult = false;
    }
}
