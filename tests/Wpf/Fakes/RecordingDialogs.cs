using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class RecordingDialogs : IDialogs
{
    public bool NextConfirmResult { get; set; } = ConfirmDialogPolicy.DefaultResult;

    public bool IsOpen { get; set; }

    public List<string> Confirms { get; } = [];

    public List<string> Informs { get; } = [];

    public bool Confirm(string message, string title = ConfirmDialogPolicy.DefaultTitle)
    {
        Confirms.Add(message);
        return NextConfirmResult;
    }

    public void Inform(string message, string title = "提示") => Informs.Add(message);
}
