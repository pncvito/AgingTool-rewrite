namespace AgingTool.Shared.Contracts.Motion;

public enum MotionConnectionState
{
    Disconnected = 0,
    Connecting = 1,
    Connected = 2,
    Resetting = 3,
    Failed = 4,
}

/// <summary>三类回零，顺序与 SPEC FR-29 一致。设零点只允许 <see cref="AbsoluteEncoder"/>。</summary>
public enum AxisHomeKind
{
    AbsoluteEncoder = 0,
    EtherCatServo = 1,
    Pulse = 2,
}

public enum JogDirection
{
    Negative = 0,
    Positive = 1,
}
