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

    public bool FailHome { get; set; }

    public bool HoldHome { get; set; }

    public bool HoldMoves { get; set; }

    public bool FailDiRead { get; set; }

    public bool FailVersionProbe { get; set; }

    public bool DropHandleOnReset { get; set; }

    public bool HandleDropped { get; set; }

    public ushort BusError { get; set; }

    public short BusErrorReadResult { get; set; }

    public int NodeOdValue { get; set; } = 1234;

    public short NodeOdResult { get; set; }

    public int SoftResetCount { get; private set; }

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

    public short BoardInit(ushort cardNo, string ip, uint baud)
    {
        HandleDropped = false;
        return Record($"BoardInit:{cardNo}:{ip}:{baud}", InitResult);
    }

    public short BoardClose(ushort cardNo) => Record($"BoardClose:{cardNo}", 0);

    public short SoftReset(ushort cardNo)
    {
        SoftResetCount++;
        if (DropHandleOnReset)
        {
            HandleDropped = true;
        }

        return Record($"SoftReset:{cardNo}", 0);
    }

    public short ClearBusError(ushort cardNo, ushort channel)
    {
        BusError = 0;
        return Record($"ClearBus:{cardNo}:{channel}", 0);
    }

    public short GetNodeOd(ushort cardNo, ushort portNum, ushort nodeNum, ushort index, ushort subIndex, ushort valueLength, out int value)
    {
        value = NodeOdValue;
        return Record($"NodeOd:{portNum}:{nodeNum}:{index}:{subIndex}:{valueLength}", NodeOdResult);
    }

    public short GetBusError(ushort cardNo, ushort channel, out ushort code)
    {
        code = BusError;
        if (HandleDropped)
        {
            return Record($"GetBus:{cardNo}:{channel}", 9);
        }

        return Record($"GetBus:{cardNo}:{channel}", BusErrorReadResult);
    }

    public short GetCardVersion(ushort cardNo, out uint version)
    {
        version = LinkUp && !HandleDropped ? 1u : 0u;
        var ok = LinkUp && !HandleDropped && !FailVersionProbe;
        return Record($"Version:{cardNo}", ok ? (short)0 : (short)7);
    }

    public short DownloadConfigFile(ushort cardNo, string fileName) =>
        Record($"Download:{cardNo}:{Path.GetFileName(fileName)}", 0);

    public short SetEquiv(ushort cardNo, ushort axis, double equiv) =>
        Record($"SetEquiv:{axis}:{equiv}", 0);

    public short SetOffsetPos(ushort cardNo, ushort axis, double offset) =>
        Record($"SetOffset:{axis}:{offset}", 0);

    public short SetSProfile(ushort cardNo, ushort axis, ushort mode, double para) =>
        Record($"SProfile:{axis}:{mode}:{para}", 0);

    public short SetProfileUnit(ushort cardNo, ushort axis, double minVel, double maxVel, double tacc, double tdec, double stopVel) =>
        Record($"SetProfile:{axis}:{minVel}:{maxVel}:{tacc}:{tdec}:{stopVel}", 0);

    public short DecStopResult { get; set; }

    public short? CheckDoneResult { get; set; }

    public bool ThrowOnCheckDone { get; set; }

    public HashSet<ushort> UnsettledStopAxes { get; } = [];

    public short SetDecStopTime(ushort cardNo, ushort axis, double stopTime) =>
        Record($"DecStop:{axis}:{stopTime}", DecStopResult);

    public short ReadCurrentSpeedUnit(ushort cardNo, ushort axis, out double speed)
    {
        speed = Axis(axis).Done ? 0 : 10;
        return Record($"Speed:{axis}", 0);
    }

    public short PmoveUnit(ushort cardNo, ushort axis, double dist, ushort posiMode)
    {
        var state = Axis(axis);
        state.Target = posiMode == 1 ? dist : state.Command + dist;
        state.Command = state.Target;
        state.Encoder = state.Target;
        state.Done = !HoldMoves;
        AfterPmove?.Invoke(axis);
        return Record($"Pmove:{axis}:{dist}:{posiMode}", 0);
    }

    public short Vmove(ushort cardNo, ushort axis, ushort dir)
    {
        Axis(axis).Done = false;
        return Record($"Vmove:{axis}:{dir}", 0);
    }

    public short Stop(ushort cardNo, ushort axis, ushort stopMode)
    {
        if (FailStopAxes.Contains(axis))
        {
            return Record($"Stop:{axis}:{stopMode}", 9);
        }

        if (!UnsettledStopAxes.Contains(axis))
        {
            Axis(axis).Done = true;
        }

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

    public short CheckDone(ushort cardNo, ushort axis)
    {
        if (ThrowOnCheckDone)
        {
            Record($"CheckDone:{axis}", 0);
            throw new InvalidOperationException("到位状态读取异常。");
        }

        return Record(
            $"CheckDone:{axis}",
            CheckDoneResult ?? (UnsettledStopAxes.Contains(axis) ? (short)0 : Axis(axis).Done ? (short)1 : (short)0));
    }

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

    public short EnableAxis(ushort cardNo, ushort axis)
    {
        if (axis == 255)
        {
            foreach (var state in _axes.Values)
            {
                state.ServoOn = true;
            }
        }
        else
        {
            Axis(axis).ServoOn = true;
        }

        return Record($"Enable:{axis}", 0);
    }

    public short DisableAxis(ushort cardNo, ushort axis)
    {
        Axis(axis).ServoOn = false;
        return Record($"Disable:{axis}", 0);
    }

    public short ClearAxisError(ushort cardNo, ushort axis) => Record($"ClearAxis:{axis}", 0);

    public bool IsServoOn(ushort cardNo, ushort axis) => Axis(axis).ServoOn;

    public short SetHomeProfileUnit(ushort cardNo, ushort axis, double lowVel, double highVel, double tacc, double tdec) =>
        Record($"HomeProfile:{axis}:{lowVel}:{highVel}:{tacc}:{tdec}", 0);

    public short SetHomeMode(ushort cardNo, ushort axis, ushort homeDir, double velMode, ushort mode, ushort posSource) =>
        Record($"HomeMode:{axis}:{homeDir}:{mode}", 0);

    public short SetHomePositionUnit(ushort cardNo, ushort axis, ushort enable, double position) =>
        Record($"HomePos:{axis}:{enable}:{position}", 0);

    public short HomeMove(ushort cardNo, ushort axis)
    {
        FinishHome(axis);
        return Record($"HomeMove:{axis}", 0);
    }

    public short GetHomeResult(ushort cardNo, ushort axis, out ushort state)
    {
        state = Axis(axis).HomeState;
        return Record($"HomeResult:{axis}", 0);
    }

    public short SetBusHomeProfile(ushort cardNo, ushort axis, ushort homeMode, double lowVel, double highVel, double tacc, double tdec, double offset) =>
        Record($"BusHomeProfile:{axis}:{homeMode}:{offset}", 0);

    public short BusHomeMove(ushort cardNo, ushort axis, bool etherCat)
    {
        FinishHome(axis);
        return Record($"BusHomeMove:{axis}:{etherCat}", 0);
    }

    public short ReadInBit(ushort cardNo, ushort bitNo)
    {
        if (FailDiRead)
        {
            return -1;
        }

        return _inputs.TryGetValue(bitNo, out var value) ? value : (short)1;
    }

    public short ReadOutBit(ushort cardNo, ushort bitNo) =>
        _outputs.TryGetValue(bitNo, out var value) ? value : (short)1;

    public short WriteOutBit(ushort cardNo, ushort bitNo, ushort onOff)
    {
        _outputs[bitNo] = (short)onOff;
        return Record($"WriteBit:{bitNo}:{onOff}", 0);
    }

    public void SetPhysicalInput(ushort channel, bool high) => _inputs[channel] = (short)(high ? 1 : 0);

    public void SetPhysicalOutput(ushort channel, bool high) => _outputs[channel] = (short)(high ? 1 : 0);

    public bool PhysicalOutputHigh(ushort channel) => ReadOutBit(0, channel) == 1;

    public void SetAxisIo(ushort axis, uint io) => Axis(axis).Io = io;

    public void SetDone(ushort axis, bool done) => Axis(axis).Done = done;

    public void SetCommand(ushort axis, double position) => Axis(axis).Command = position;

    public void SetEncoder(ushort axis, double position) => Axis(axis).Encoder = position;

    public double CommandOf(ushort axis) => Axis(axis).Command;

    public double EncoderOf(ushort axis) => Axis(axis).Encoder;

    public void HoldNextMove(ushort axis) => Axis(axis).Done = false;

    /// <summary>点位运动完成后改写指令位置、编码器或限位，用来模拟到位偏差和离限位。</summary>
    public Action<ushort>? AfterPmove { get; set; }

    public HashSet<ushort> FailStopAxes { get; } = [];

    public void CompleteHome(ushort axis)
    {
        HoldHome = false;
        FinishHome(axis);
    }

    private void FinishHome(ushort axis)
    {
        var state = Axis(axis);
        state.Done = true;
        state.HomeState = FailHome || HoldHome ? (ushort)0 : (ushort)1;
        if (!FailHome)
        {
            state.Command = 0;
            state.Encoder = 0;
        }
    }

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

        public bool ServoOn { get; set; }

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
