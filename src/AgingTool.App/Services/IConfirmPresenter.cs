namespace AgingTool.App.Services;

/// <summary>Shows a confirmation or information prompt. Production uses WPF; tests record calls.</summary>
public interface IConfirmPresenter
{
    bool ShowConfirm(string title, string message);

    void ShowInform(string title, string message);
}
