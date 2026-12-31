using System.Collections.ObjectModel;
using AgingTool.App.Services;
using Prism.Commands;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

public sealed class ToastHostViewModel : BindableBase
{
    private readonly IToastService _toasts;

    public ToastHostViewModel(IToastService toasts)
    {
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        DismissCommand = new DelegateCommand<ToastItem>(Dismiss);
        _toasts.Changed += OnToastsChanged;
        Refresh();
    }

    public ObservableCollection<ToastItem> Items { get; } = [];

    public DelegateCommand<ToastItem> DismissCommand { get; }

    public void Tick()
    {
        _toasts.Tick();
        Refresh();
    }

    private void Dismiss(ToastItem? item)
    {
        if (item is null)
        {
            return;
        }

        _toasts.Dismiss(item.Id);
    }

    private void OnToastsChanged() => UiDispatch.BeginInvoke(Refresh);

    private void Refresh()
    {
        Items.Clear();
        foreach (var item in _toasts.Visible)
        {
            Items.Add(item);
        }
    }
}
