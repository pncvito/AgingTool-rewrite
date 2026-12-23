namespace AgingTool.App.Services;

public interface IToastService
{
    IReadOnlyList<ToastItem> Visible { get; }

    event Action? Changed;

    void Show(string message, ToastKind kind = ToastKind.Info);

    void Dismiss(Guid id);

    /// <summary>Drop items whose lifetime has elapsed. The shell timer and tests both call this.</summary>
    void Tick();
}
