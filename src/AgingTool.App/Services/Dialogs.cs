namespace AgingTool.App.Services;

/// <summary>App-layer Dialogs service. Confirmation always goes through <see cref="ConfirmDialogPolicy"/>.</summary>
public sealed class AppDialogs : IDialogs
{
    private readonly IConfirmPresenter _presenter;
    private int _openCount;

    public AppDialogs(IConfirmPresenter presenter)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
    }

    public bool IsOpen => Volatile.Read(ref _openCount) > 0;

    public bool Confirm(string message, string title = ConfirmDialogPolicy.DefaultTitle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        title = string.IsNullOrWhiteSpace(title) ? ConfirmDialogPolicy.DefaultTitle : title;
        Interlocked.Increment(ref _openCount);
        try
        {
            return _presenter.ShowConfirm(title, message);
        }
        finally
        {
            Interlocked.Decrement(ref _openCount);
        }
    }

    public void Inform(string message, string title = "提示")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        title = string.IsNullOrWhiteSpace(title) ? "提示" : title;
        Interlocked.Increment(ref _openCount);
        try
        {
            _presenter.ShowInform(title, message);
        }
        finally
        {
            Interlocked.Decrement(ref _openCount);
        }
    }
}
