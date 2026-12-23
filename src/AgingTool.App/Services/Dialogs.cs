namespace AgingTool.App.Services;

/// <summary>App-layer Dialogs service. Confirmation always goes through <see cref="ConfirmDialogPolicy"/>.</summary>
public sealed class AppDialogs : IDialogs
{
    private readonly IConfirmPresenter _presenter;

    public AppDialogs(IConfirmPresenter presenter)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
    }

    public bool Confirm(string message, string title = ConfirmDialogPolicy.DefaultTitle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        title = string.IsNullOrWhiteSpace(title) ? ConfirmDialogPolicy.DefaultTitle : title;
        return _presenter.ShowConfirm(title, message);
    }

    public void Inform(string message, string title = "提示")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        title = string.IsNullOrWhiteSpace(title) ? "提示" : title;
        _presenter.ShowInform(title, message);
    }
}
