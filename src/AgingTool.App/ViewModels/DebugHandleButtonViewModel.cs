using AgingTool.Shared.Contracts.Motion;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>控制手柄上的一个方向。仅对应轴组已配置的轴。</summary>
public sealed class DebugHandleButtonViewModel : BindableBase
{
    public DebugHandleButtonViewModel(string axisName, JogDirection direction, string label)
    {
        AxisName = axisName ?? "";
        Direction = direction;
        Label = label ?? "";
    }

    public string AxisName { get; }

    public JogDirection Direction { get; }

    public string Label { get; }

    public bool IsPositive => Direction == JogDirection.Positive;
}
