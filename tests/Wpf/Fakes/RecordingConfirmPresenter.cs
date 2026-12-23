using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class RecordingConfirmPresenter : IConfirmPresenter
{
    public bool EnterPressed { get; set; }

    public bool? ExplicitAnswer { get; set; }

    public string? LastTitle { get; private set; }

    public string? LastMessage { get; private set; }

    public bool ShowConfirm(string title, string message)
    {
        LastTitle = title;
        LastMessage = message;
        if (EnterPressed)
        {
            return ConfirmDialogPolicy.ResultFromEnterKey();
        }

        return ExplicitAnswer ?? ConfirmDialogPolicy.DefaultResult;
    }

    public void ShowInform(string title, string message)
    {
        LastTitle = title;
        LastMessage = message;
    }
}
