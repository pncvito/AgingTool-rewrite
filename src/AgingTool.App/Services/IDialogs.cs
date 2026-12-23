namespace AgingTool.App.Services;

/// <summary>
/// App-layer dialogs. Prism <c>IDialogService</c> is not used (ARCH §1.2).
/// </summary>
public interface IDialogs
{
    /// <summary>Yes/No confirmation. The default button is 否.</summary>
    bool Confirm(string message, string title = ConfirmDialogPolicy.DefaultTitle);

    void Inform(string message, string title = "提示");
}
