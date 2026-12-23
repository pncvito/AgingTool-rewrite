using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>Alarm sidebar skeleton. Live alarms land in T27.</summary>
public sealed class AlarmPanelViewModel : BindableBase
{
    public string Title { get; } = "告警";

    public string EmptyText { get; } = "当前没有活动告警";
}
