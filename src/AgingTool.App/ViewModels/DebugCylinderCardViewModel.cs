using AgingTool.Shared.Contracts.Motion;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>气缸卡片。原位与到位不是恰好一个有信号时给出报警指示。</summary>
public sealed class DebugCylinderCardViewModel : BindableBase
{
    private bool? _retracted;
    private bool? _extended;
    private string? _error;

    public DebugCylinderCardViewModel(string name)
    {
        Name = name ?? "";
    }

    public string Name { get; }

    public bool? Retracted
    {
        get => _retracted;
        private set
        {
            if (SetProperty(ref _retracted, value))
            {
                RaiseSensorProperties();
            }
        }
    }

    public bool? Extended
    {
        get => _extended;
        private set
        {
            if (SetProperty(ref _extended, value))
            {
                RaiseSensorProperties();
            }
        }
    }

    public string? Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                RaisePropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public bool SensorAlarm => !HasExactlyOneSensor();

    public string RetractedText => FormatSensor(Retracted);

    public string ExtendedText => FormatSensor(Extended);

    public string SensorText => SensorAlarm ? "传感器异常" : (Retracted == true ? "原位" : "到位");

    public void Apply(CylinderStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Retracted = status.Retracted;
        Extended = status.Extended;
        Error = status.Error;
        RaiseSensorProperties();
    }

    private bool HasExactlyOneSensor()
    {
        var retractedOn = Retracted == true;
        var extendedOn = Extended == true;
        return retractedOn ^ extendedOn;
    }

    private void RaiseSensorProperties()
    {
        RaisePropertyChanged(nameof(RetractedText));
        RaisePropertyChanged(nameof(ExtendedText));
        RaisePropertyChanged(nameof(SensorAlarm));
        RaisePropertyChanged(nameof(SensorText));
    }

    private static string FormatSensor(bool? value) => value switch
    {
        true => "有信号",
        false => "无信号",
        _ => "未知",
    };
}
