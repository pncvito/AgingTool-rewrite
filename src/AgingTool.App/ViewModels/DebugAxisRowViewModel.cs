using AgingTool.Shared.Contracts.Motion;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>手动调试页轴状态行。位置为指令位置，编码器为反馈位置。</summary>
public sealed class DebugAxisRowViewModel : BindableBase
{
    private double _commandPosition;
    private double _encoderPosition;
    private bool _positiveLimit;
    private bool _negativeLimit;
    private bool _origin;
    private bool _alarm;
    private bool _moving;
    private bool _isHomed;
    private bool _enabled;
    private bool _canSetZero;

    public DebugAxisRowViewModel(string name, AxisHomeKind homeKind)
    {
        Name = name ?? "";
        HomeKind = homeKind;
        _canSetZero = homeKind == AxisHomeKind.AbsoluteEncoder;
    }

    public string Name { get; }

    public AxisHomeKind HomeKind { get; }

    public bool CanSetZero
    {
        get => _canSetZero;
        private set => SetProperty(ref _canSetZero, value);
    }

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

    public bool PositiveLimit
    {
        get => _positiveLimit;
        private set
        {
            if (SetProperty(ref _positiveLimit, value))
            {
                RaisePropertyChanged(nameof(PositiveLimitText));
            }
        }
    }

    public bool NegativeLimit
    {
        get => _negativeLimit;
        private set
        {
            if (SetProperty(ref _negativeLimit, value))
            {
                RaisePropertyChanged(nameof(NegativeLimitText));
            }
        }
    }

    public bool Origin
    {
        get => _origin;
        private set
        {
            if (SetProperty(ref _origin, value))
            {
                RaisePropertyChanged(nameof(OriginText));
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

    public bool Enabled
    {
        get => _enabled;
        private set
        {
            if (SetProperty(ref _enabled, value))
            {
                RaisePropertyChanged(nameof(EnabledText));
            }
        }
    }

    public string PositiveLimitText => PositiveLimit ? "触发" : "—";

    public string NegativeLimitText => NegativeLimit ? "触发" : "—";

    public string OriginText => Origin ? "触发" : "—";

    public string AlarmText => Alarm ? "报警" : "正常";

    public string MovingText => Moving ? "运行" : "停止";

    public string HomedText => IsHomed ? "已回零" : "未回零";

    public string EnabledText => Enabled ? "使能" : "未使能";

    public void Apply(AxisStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        CommandPosition = status.CommandPosition;
        EncoderPosition = status.EncoderPosition;
        PositiveLimit = status.PositiveLimit;
        NegativeLimit = status.NegativeLimit;
        Origin = status.Origin;
        Alarm = status.Alarm;
        Moving = status.Moving;
        IsHomed = status.IsHomed;
        Enabled = status.Enabled;
    }

    public void ApplyHomeKind(AxisHomeKind homeKind)
    {
        CanSetZero = homeKind == AxisHomeKind.AbsoluteEncoder;
    }
}
