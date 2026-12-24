using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class RecordingDialogs : IDialogs
{
    public bool NextConfirmResult { get; set; } = ConfirmDialogPolicy.DefaultResult;

    public Queue<bool> ConfirmResults { get; } = new();

    public bool IsOpen { get; set; }

    public List<string> Confirms { get; } = [];

    public List<string> Informs { get; } = [];

    public bool Confirm(string message, string title = ConfirmDialogPolicy.DefaultTitle)
    {
        Confirms.Add(message);
        if (ConfirmResults.Count > 0)
        {
            return ConfirmResults.Dequeue();
        }

        return NextConfirmResult;
    }

    public void Inform(string message, string title = "提示") => Informs.Add(message);
}
