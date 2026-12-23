using AgingTool.Modules.Motion;

namespace AgingTool.Tests.Fakes;

/// <summary>内存里的雷赛驱动替身。不加载 LTSMC / LTDMC。</summary>
internal sealed class FakeLeadshineDriver : ILeadshineDriver
{
    private readonly Dictionary<ushort, AxisState> _axes = [];
    private readonly Dictionary<ushort, short> _inputs = [];
    private readonly Dictionary<ushort, short> _outputs = [];
    private int _active;
    private int _maxConcurrent;

    public FakeLeadshineDriver(LeadshineCardKind kind = LeadshineCardKind.Smc)
    {
        Kind = kind;
    }

    public LeadshineCardKind Kind { get; }

    public bool Loaded { get; set; } = true;

    public bool LinkUp { get; set; } = true;

    public short InitResult { get; set; }

    public short ResetResult { get; set; }

    public bool FailHome { get; set; }

    public List<string> Calls { get; } = [];

    public int MaxConcurrent
    {
        get
        {
            lock (Calls)
            {
                return _maxConcurrent;
            }
        }
    }

    public TaskCompletionSource? DelayNext { get; set; }

    public TaskCompletionSource? Entered { get; set; }

    public bool TryLoad(out string error)
    {
        error = Loaded ? "" : "无法加载驱动。";
        return Loaded;
    }

    public short BoardInit(ushort cardNo, string ip) => Record($"BoardInit:{cardNo}:{ip}", InitResult);

    public short BoardClose(ushort cardNo) => Record($"BoardClose:{cardNo}", 0);

    public short BoardReset(ushort cardNo) => Record($"BoardReset:{cardNo}", ResetResult);

    public bool ProbeLink(ushort cardNo)
    {
        Record($"ProbeLink:{cardNo}", 0);
        return LinkUp;
    }

    public short SetEquiv(ushort cardNo, ushort axis, double equiv) =>
        Record($"SetEquiv:{axis}:{equiv}", 0);

    public short SetProfileUnit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel) =>
        Record($"SetProfile:{axis}:{maxVel}", 0);

    public short PmoveUnit(ushort cardNo, ushort axis, double dist, ushort posiMode)
    {
        var state = Axis(axis);
        state.Target = posiMode == 1 ? dist : state.Command + dist;
        state.Command = state.Target;
        state.Encoder = state.Target;
        state.Done = true;
        return Record($"Pmove:{axis}:{dist}:{posiMode}", 0);
    }

    public short Vmove(ushort cardNo, ushort axis, ushort dir)
    {
        Axis(axis).Done = false;
        return Record($"Vmove:{axis}:{dir}", 0);
    }

    public short Stop(ushort cardNo, ushort axis, ushort stopMode)
    {
        Axis(axis).Done = true;
        return Record($"Stop:{axis}:{stopMode}", 0);
    }

    public short EmergencyStop(ushort cardNo)
    {
        foreach (var axis in _axes.Values)
        {
            axis.Done = true;
        }

        return Record($"Emg:{cardNo}", 0);
    }

    public short CheckDone(ushort cardNo, ushort axis) =>
        Record($"CheckDone:{axis}", Axis(axis).Done ? (short)1 : (short)0);

    public short GetPositionUnit(ushort cardNo, ushort axis, out double position)
    {
        position = Axis(axis).Command;
        return Record($"GetPos:{axis}", 0);
    }

    public short GetEncoderUnit(ushort cardNo, ushort axis, out double position)
    {
        position = Axis(axis).Encoder;
        return Record($"GetEnc:{axis}", 0);
    }

    public short SetPositionUnit(ushort cardNo, ushort axis, double position)
    {
        Axis(axis).Command = position;
        return Record($"SetPos:{axis}:{position}", 0);
    }

    public short SetEncoderUnit(ushort cardNo, ushort axis, double position)
    {
        Axis(axis).Encoder = position;
        return Record($"SetEnc:{axis}:{position}", 0);
    }

    public uint AxisIoStatus(ushort cardNo, ushort axis) => (uint)Record($"AxisIo:{axis}", (short)Axis(axis).Io);

    public short WriteServo(ushort cardNo, ushort axis, ushort onOff)
    {
        Axis(axis).Servo = onOff;
        return Record($"Servo:{axis}:{onOff}", 0);
    }

    public short ReadServo(ushort cardNo, ushort axis) => (short)Axis(axis).Servo;

    public short SetHomeProfileUnit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec) =>
        Record($"HomeProfile:{axis}", 0);

    public short SetHomeMode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource) =>
        Record($"HomeMode:{axis}:{mode}", 0);

    public short HomeMove(ushort cardNo, ushort axis)
    {
        var state = Axis(axis);
        state.Done = true;
        state.HomeState = FailHome ? (ushort)1 : (ushort)0;
        if (!FailHome)
        {
            state.Command = 0;
            state.Encoder = 0;
        }

        return Record($"HomeMove:{axis}", 0);
    }

    public short GetHomeResult(ushort cardNo, ushort axis, out ushort state)
    {
        state = Axis(axis).HomeState;
        return Record($"HomeResult:{axis}", 0);
    }

    public short SetBusHomeProfile(ushort cardNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset) =>
        Record($"BusHomeProfile:{axis}:{homeMode}", 0);

    public short BusHomeMove(ushort cardNo, ushort axis)
    {
        var state = Axis(axis);
        state.Done = true;
        state.HomeState = FailHome ? (ushort)1 : (ushort)0;
        if (!FailHome)
        {
            state.Command = 0;
            state.Encoder = 0;
        }

        return Record($"BusHomeMove:{axis}", 0);
    }

    public short ReadInBit(ushort cardNo, ushort bitNo) =>
        _inputs.TryGetValue(bitNo, out var value) ? value : (short)1;

    public short ReadOutBit(ushort cardNo, ushort bitNo) =>
        _outputs.TryGetValue(bitNo, out var value) ? value : (short)1;

    public short WriteOutBit(ushort cardNo, ushort bitNo, ushort onOff)
    {
        _outputs[bitNo] = (short)onOff;
        return Record($"WriteBit:{bitNo}:{onOff}", 0);
    }

    public uint ReadOutPort(ushort cardNo, ushort portNo)
    {
        uint value = 0;
        for (var bit = 0; bit < 32; bit++)
        {
            var channel = (ushort)(portNo * 32 + bit);
            if (ReadOutBit(cardNo, channel) == 1)
            {
                value |= 1u << bit;
            }
        }

        return value;
    }

    public short WriteOutPort(ushort cardNo, ushort portNo, uint value)
    {
        for (var bit = 0; bit < 32; bit++)
        {
            var channel = (ushort)(portNo * 32 + bit);
            _outputs[channel] = (short)(((value >> bit) & 1u) == 1 ? 1 : 0);
        }

        return Record($"WritePort:{portNo}:{value}", 0);
    }

    public short WriteOutPortMasked(ushort cardNo, ushort portNo, uint mask, uint value)
    {
        var current = ReadOutPort(cardNo, portNo);
        var next = (current & ~mask) | (value & mask);
        Record($"Masked:{portNo}:{mask}:{value}", 0);
        return WriteOutPort(cardNo, portNo, next);
    }

    public void SetPhysicalInput(ushort channel, bool high) => _inputs[channel] = (short)(high ? 1 : 0);

    public void SetPhysicalOutput(ushort channel, bool high) => _outputs[channel] = (short)(high ? 1 : 0);

    public bool PhysicalOutputHigh(ushort channel) => ReadOutBit(0, channel) == 1;

    public void SetAxisIo(ushort axis, uint io) => Axis(axis).Io = io;

    public void SetDone(ushort axis, bool done) => Axis(axis).Done = done;

    private short Record(string call, short result)
    {
        var now = Interlocked.Increment(ref _active);
        try
        {
            lock (Calls)
            {
                if (now > _maxConcurrent)
                {
                    _maxConcurrent = now;
                }

                Calls.Add(call);
            }

            var entered = Entered;
            Entered = null;
            entered?.TrySetResult();
            var delay = DelayNext;
            DelayNext = null;
            delay?.Task.GetAwaiter().GetResult();
            return result;
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    private AxisState Axis(ushort axis)
    {
        if (!_axes.TryGetValue(axis, out var state))
        {
            state = new AxisState();
            _axes[axis] = state;
        }

        return state;
    }

    private sealed class AxisState
    {
        public double Command { get; set; }

        public double Encoder { get; set; }

        public double Target { get; set; }

        public bool Done { get; set; } = true;

        public ushort HomeState { get; set; }

        public ushort Servo { get; set; }

        public uint Io { get; set; }
    }
}

internal sealed class FakeLeadshineDriverFactory : ILeadshineDriverFactory
{
    private readonly FakeLeadshineDriver _driver;

    public FakeLeadshineDriverFactory(FakeLeadshineDriver driver)
    {
        _driver = driver;
    }

    public bool CanLoad(LeadshineCardKind kind, out string error) => _driver.TryLoad(out error);

    public ILeadshineDriver Create(LeadshineCardKind kind) => _driver;
}

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}
