using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeToastService : IToastService
{
    public List<(string Message, ToastKind Kind)> Shown { get; } = [];

    public IReadOnlyList<ToastItem> Visible { get; } = [];

    public event Action? Changed;

    public void Show(string message, ToastKind kind = ToastKind.Info)
    {
        Shown.Add((message, kind));
        Changed?.Invoke();
    }

    public void Dismiss(Guid id)
    {
    }

    public void Tick()
    {
    }
}
