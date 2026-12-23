using AgingTool.Shared.Contracts.Motion;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>Live axis row on the run-monitor coordinate table.</summary>
public sealed class AxisCoordinateRowViewModel : BindableBase
{
    private double _commandPosition;
    private double _encoderPosition;
    private bool _isHomed;
    private bool _alarm;
    private bool _moving;
    private bool _enabled;

    public AxisCoordinateRowViewModel(string name)
    {
        Name = name ?? "";
    }

    public string Name { get; }

    public double CommandPosition
    {
        get => _commandPosition;
        private set => SetProperty(ref _commandPosition, value);
    }

    public double EncoderPosition
    {
        get => _encoderPosition;
        private set => SetProperty(ref _encoderPosition, value);
    }

    public bool IsHomed
    {
        get => _isHomed;
        private set
        {
            if (SetProperty(ref _isHomed, value))
            {
                RaisePropertyChanged(nameof(HomedText));
            }
        }
    }

    public bool Alarm
    {
        get => _alarm;
        private set
        {
            if (SetProperty(ref _alarm, value))
            {
                RaisePropertyChanged(nameof(AlarmText));
            }
        }
    }

    public bool Moving
    {
        get => _moving;
        private set
        {
            if (SetProperty(ref _moving, value))
            {
                RaisePropertyChanged(nameof(MovingText));
            }
        }
    }

    public bool Enabled
    {
        get => _enabled;
        private set => SetProperty(ref _enabled, value);
    }

    public string HomedText => IsHomed ? "已回零" : "未回零";

    public string AlarmText => Alarm ? "报警" : "正常";

    public string MovingText => Moving ? "运动中" : "停止";

    public void Apply(AxisStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        CommandPosition = status.CommandPosition;
        EncoderPosition = status.EncoderPosition;
        IsHomed = status.IsHomed;
        Alarm = status.Alarm;
        Moving = status.Moving;
        Enabled = status.Enabled;
    }
}
