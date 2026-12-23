using System.Windows;
using MahApps.Metro.Controls;

namespace AgingTool.App.Dialogs;

public partial class InformDialog : MetroWindow
{
    public InformDialog(string title, string message)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
