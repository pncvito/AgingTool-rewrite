using System.Collections.ObjectModel;
using System.Windows;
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

    private void OnToastsChanged() => DispatchToUi(Refresh);

    /// <summary>
    /// 后台线程调用 <see cref="IToastService.Show"/> 时，把集合更新切回 UI 线程。
    /// 没有 WPF Dispatcher 的测试环境直接在当前线程刷新。
    /// </summary>
    internal static void DispatchToUi(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!OperatingSystem.IsWindows())
        {
            action();
            return;
        }

        DispatchToUiCore(action);
    }

    private static void DispatchToUiCore(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            dispatcher.BeginInvoke(action);
        }
        catch (Exception)
        {
            // Dispatcher may already be shutting down.
        }
    }

    private void Refresh()
    {
        Items.Clear();
        foreach (var item in _toasts.Visible)
        {
            Items.Add(item);
        }
    }
}
