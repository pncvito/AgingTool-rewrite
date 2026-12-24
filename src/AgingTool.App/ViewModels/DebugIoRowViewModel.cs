using AgingTool.Shared.Contracts.Motion;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>DI 状态行或 DO 开关行。</summary>
public sealed class DebugIoRowViewModel : BindableBase
{
    private bool? _value;

    public DebugIoRowViewModel(string name, int channel, bool isOutput)
    {
        Name = name ?? "";
        Channel = channel;
        IsOutput = isOutput;
    }

    public string Name { get; }

    public int Channel { get; }

    public bool IsOutput { get; }

    public bool? Value
    {
        get => _value;
        private set
        {
            if (SetProperty(ref _value, value))
            {
                RaisePropertyChanged(nameof(ValueText));
                RaisePropertyChanged(nameof(IsOn));
            }
        }
    }

    public bool IsOn => Value == true;

    public string ValueText => Value switch
    {
        true => "开",
        false => "关",
        _ => "未知",
    };

    public void Apply(IoSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Value = sample.Value;
    }
}
