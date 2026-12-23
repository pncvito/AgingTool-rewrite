using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>Board-connection sidebar skeleton. Live status lands in T26.</summary>
public sealed class BoardPanelViewModel : BindableBase
{
    public string Title { get; } = "板卡连接";

    public string ConfigDirectory { get; } = "—";

    public string Machine { get; } = "—";

    public string Board { get; } = "—";

    public string AxisCount { get; } = "—";

    public string SafetyOptions { get; } = "—";

    public string ConnectionStatus { get; } = "未连接";
}
