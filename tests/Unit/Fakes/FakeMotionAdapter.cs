using System.Globalization;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Fakes;

/// <summary>
/// 只在测试程序集里的运动替身。生产工程不得引用它，也没有编译符号可以打开仿真。
/// 回零、到位和气缸都立即完成，不会真的等 <see cref="MotionLimits"/> 里的超时。
/// 失败路径用下面的脚本开关。安全采样由脚本属性决定，不在这里做去抖。
/// 驱动调用进同一把锁；<see cref="ConnectionStateChanged"/> 在锁内同步触发，处理函数可以读状态，不要再调用驱动方法。
/// </summary>
public sealed class FakeMotionAdapter : IMotionAdapter
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _serial = new(1, 1);
    private readonly Dictionary<string, AxisRuntime> _axes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CylinderRuntime> _cylinders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _outputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double SafetyDistance, double MaxTravel)> _searches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Min, double Max)> _strokes = new(StringComparer.Ordinal);

    private MotionConfigProjection _config;
    private MotionConnectionState _state = MotionConnectionState.Disconnected;
    private string? _lastError;
    private int _heartbeatFailures;
    private int _active;
    private int _maxConcurrent;
    private TaskCompletionSource? _delayNext;
    private TaskCompletionSource? _driverEntered;
    private static readonly MotionConfigProjection EmptyConfig = new();

    public FakeMotionAdapter(MotionConfigProjection? config = null)
    {
        _config = config ?? new MotionConfigProjection();
    }

    public MotionConnectionState ConnectionState
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public bool IsConnected => ConnectionState == MotionConnectionState.Connected;

    public string? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    public string? SafetyConfigWarning
    {
        get
        {
            lock (_gate)
            {
                return SafetyWarningCore();
            }
        }
    }

    public MotionConfigProjection Config
    {
        get
        {
            lock (_gate)
            {
                return _state == MotionConnectionState.Connected ? _config : EmptyConfig;
            }
        }
    }

    public MotionConfigProjection LoadedConfig
    {
        get
        {
            lock (_gate)
            {
                return _config;
            }
        }
    }

    public bool AutoOpen { get; set; } = true;

    public event Action<MotionConnectionState>? ConnectionStateChanged;

    /// <summary>为 true 时 <see cref="ConnectAsync"/> 进入 Failed，不装载轴。</summary>
    public bool FailConnect { get; set; }

    /// <summary>为 true 时每次已连接的心跳都算一次通讯失败。</summary>
    public bool FailHeartbeat { get; set; }

    /// <summary>为 true 时全轴急停返回失败，轴保持原运动状态。</summary>
    public bool FailEmergencyStop { get; set; }

    /// <summary>为 true 时 <see cref="ResetAsync"/> 停在 Resetting，直到 <see cref="CompleteReset"/>。</summary>
    public bool HoldResetting { get; set; }

    /// <summary>这些输出的写入返回失败。</summary>
    public HashSet<string> FailDoWrites { get; } = new(StringComparer.Ordinal);

    /// <summary>非空时 <see cref="StopAllAxesAsync"/> 等到该任务完成才真正停轴。</summary>
    public TaskCompletionSource? StopAllHold { get; set; }

    public bool FailAllHomes { get; set; }

    public HashSet<string> AxesThatFailHome { get; } = new(StringComparer.Ordinal);

    /// <summary>这些轴的减速停抛出 <see cref="AxisStopUnconfirmedException"/>，并保持运动标志。</summary>
    public HashSet<string> UnconfirmedStopAxes { get; } = new(StringComparer.Ordinal);

    /// <summary>这些轴的等待到位运动抛出 <see cref="AxisStopUnconfirmedException"/>。</summary>
    public HashSet<string> UnconfirmedMoveAxes { get; } = new(StringComparer.Ordinal);

    /// <summary>非空时回零等到该任务完成或取消。</summary>
    public TaskCompletionSource? HomeHold { get; set; }

    /// <summary>为 true 时门已打开但原始开门列表为空。</summary>
    public bool DoorOpenWithoutNames { get; set; }

    /// <summary>
    /// 大于等于 <see cref="MotionLimits.StatusReadFailureLimit"/> 时，等待到位的运动和减速停立即失败，并清运动标志。
    /// </summary>
    public int StatusReadFailures { get; set; }

    public bool FailCylinderMoves { get; set; }

    /// <summary>只让伸出失败，预检缩回复位仍可通过。</summary>
    public bool FailCylinderExtend { get; set; }

    /// <summary>气缸等待传感器期间保持，直到取消。取消时按真适配器返回「已取消。」。</summary>
    public bool HoldCylinderMoves { get; set; }

    /// <summary>DO 写入期间保持，直到取消。取消时按真适配器返回「已取消。」。</summary>
    public bool HoldDoWrites { get; set; }

    private readonly TaskCompletionSource _heldIoReleased =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseHeldIo() => _heldIoReleased.TrySetResult();

    public bool FailSearch { get; set; }

    /// <summary>点动中读取状态时立刻走到行程端并置限位。寻限位测试打开它。</summary>
    public bool AutoHitLimitsOnJog { get; set; }

    public double? LastJogVelocity { get; private set; }

    public List<(string AxisName, JogDirection Direction, double Velocity)> JogCalls { get; } = [];

    public double? LastMoveVelocity { get; private set; }

    public int StopAxisCalls { get; private set; }

    public int EmergencyStopCalls { get; private set; }

    public bool FailSafetyRead { get; set; }

    /// <summary>等待到位的绝对运动保持 Moving，直到停止或 <see cref="ReleaseWaitedMoves"/>。</summary>
    public bool HoldWaitedMoves { get; set; }

    private readonly TaskCompletionSource _waitedMovesReleased =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool EmergencyStop { get; set; }

    public bool SafetyCircuitOpen { get; set; }

    public bool SafetyStart { get; set; }

    public bool SafetyStop { get; set; }

    public bool SafetyReset { get; set; }

    public bool DoorOpen { get; set; }

    public bool GratingBlocked { get; set; }

    public bool DoorShield { get; set; }

    public bool GratingShield { get; set; }

    /// <summary>为 true 时 <see cref="SafetyConfigWarning"/> 返回 <see cref="SafetyConfigWarningOverride"/>。</summary>
    public bool OverrideSafetyConfigWarning { get; set; }

    public string? SafetyConfigWarningOverride { get; set; }

    /// <summary>设零点且要求写回 Axis.Json 时使用的硬件配置目录。</summary>
    public string? HardwareDirectory { get; set; }

    /// <summary>下一次拿到驱动锁之后、执行操作之前等待它。用完即清空。</summary>
    public TaskCompletionSource? DelayNextDriverCall
    {
        get
        {
            lock (_gate)
            {
                return _delayNext;
            }
        }
        set
        {
            lock (_gate)
            {
                _delayNext = value;
            }
        }
    }

    /// <summary>已进入驱动锁、尚未等待 <see cref="DelayNextDriverCall"/> 时被置位。用完即清空。</summary>
    public TaskCompletionSource? DriverEntered
    {
        get
        {
            lock (_gate)
            {
                return _driverEntered;
            }
        }
        set
        {
            lock (_gate)
            {
                _driverEntered = value;
            }
        }
    }

    public int MaxConcurrentDriverCalls
    {
        get
        {
            lock (_gate)
            {
                return _maxConcurrent;
            }
        }
    }

    public Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default) =>
        ExclusiveAsync(ConnectCore, cancellationToken);

    public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
        ExclusiveAsync(DisconnectCore, cancellationToken);

    public Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default) =>
        ExclusiveAsync(ResetCore, cancellationToken);

    public void PulseHeartbeat() => Exclusive(PulseCore);

    public AxisStatus? GetAxisStatus(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return Exclusive(() =>
        {
            var axis = AxisCore(axisName);
            if (axis is null)
            {
                return null;
            }

            ApplyJogLimits(axis);
            return axis.Snapshot();
        });
    }

    public IReadOnlyList<AxisStatus> ReadAxisStatuses() =>
        Exclusive(ReadAxesCore);

    public string? GetAxisError(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return Exclusive(() => AxisCore(axisName)?.Error);
    }

    public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => ClearAlarmCore(axisName), cancellationToken);
    }

    public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => EnableCore(axisName), cancellationToken);
    }

    public async Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        if (HomeHold is not null)
        {
            Exclusive(() =>
            {
                var axis = AxisCore(axisName);
                if (axis is not null)
                {
                    axis.Moving = true;
                }

                return true;
            });
            try
            {
                await HomeHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await StopAxisAsync(axisName, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }

        return await ExclusiveAsync(() => HomeAxisCore(axisName), cancellationToken).ConfigureAwait(false);
    }

    public Task<OperationResult> HomeAxesAsync(IReadOnlyList<string> axisNames, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(axisNames);
        return ExclusiveAsync(() => HomeAxesCore(axisNames), cancellationToken);
    }

    public Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisGroup);
        return ExclusiveAsync(() => HomeGroupCore(axisGroup), cancellationToken);
    }

    public bool IsAxisHomed(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return Exclusive(() => _state == MotionConnectionState.Connected && AxisCore(axisName)?.Homed == true);
    }

    public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => ClearPositionCore(axisName), cancellationToken);
    }

    public Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => SetZeroCore(axisName, persistAxisJson), cancellationToken);
    }

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        string speedName,
        bool waitForInPosition,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        ArgumentException.ThrowIfNullOrWhiteSpace(speedName);
        if (UnconfirmedMoveAxes.Contains(axisName))
        {
            throw new AxisStopUnconfirmedException(axisName);
        }

        if (HoldWaitedMoves && waitForInPosition)
        {
            return HoldWaitedMoveAsync(axisName, position, speedName, cancellationToken);
        }

        return ExclusiveAsync(
            () => MoveAbsoluteCore(axisName, position, speedName, waitForInPosition),
            cancellationToken);
    }

    public void ReleaseWaitedMoves() => _waitedMovesReleased.TrySetResult();

    private async Task<OperationResult> HoldWaitedMoveAsync(
        string axisName,
        double position,
        string speedName,
        CancellationToken cancellationToken)
    {
        var started = await ExclusiveAsync(
                () => MoveAbsoluteCore(axisName, position, speedName, waitForInPosition: false),
                cancellationToken)
            .ConfigureAwait(false);
        if (!started.Success)
        {
            return started;
        }

        try
        {
            await _waitedMovesReleased.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await StopAxisAsync(axisName, CancellationToken.None).ConfigureAwait(false);
            return OperationResult.Fail("已取消。");
        }

        return await ExclusiveAsync(
                () =>
                {
                    var axis = AxisCore(axisName);
                    if (axis is null)
                    {
                        return MissingAxis(axisName);
                    }

                    axis.Command = position;
                    axis.Encoder = position;
                    axis.Moving = false;
                    return OperationResult.Ok();
                },
                CancellationToken.None)
            .ConfigureAwait(false);
    }

    public Task<OperationResult> MoveAbsoluteAtVelocityAsync(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(
            () => MoveToCore(axisName, position, velocity, waitForInPosition),
            cancellationToken);
    }

    public Task<OperationResult> MoveRelativeAtVelocityAsync(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(
            () => MoveRelativeCore(axisName, distance, velocity, waitForInPosition),
            cancellationToken);
    }

    public Task<OperationResult> JogAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => JogCore(axisName, direction, velocity), cancellationToken);
    }

    public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => StopAxisCore(axisName), cancellationToken);
    }

    public async Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default)
    {
        if (StopAllHold is not null)
        {
            await StopAllHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await ExclusiveAsync(StopAllCore, cancellationToken).ConfigureAwait(false);
    }

    public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default) =>
        ExclusiveAsync(EmergencyStopCore, cancellationToken);

    public CylinderStatus? GetCylinderStatus(string cylinderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return Exclusive(() => CylinderCore(cylinderName)?.Snapshot());
    }

    public IReadOnlyList<CylinderStatus> ReadCylinderStatuses() =>
        Exclusive(ReadCylindersCore);

    public string? GetCylinderError(string cylinderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return Exclusive(() => CylinderCore(cylinderName)?.Error);
    }

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return HoldIoAsync(() => ExtendCore(cylinderName, waitForSensor), HoldCylinderMoves && waitForSensor, cancellationToken);
    }

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return HoldIoAsync(() => RetractCore(cylinderName, waitForSensor), HoldCylinderMoves && waitForSensor, cancellationToken);
    }

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return ExclusiveAsync(() => ActCore(cylinderName), cancellationToken);
    }

    public Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default) =>
        ExclusiveAsync(CylindersOffCore, cancellationToken);

    public Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ExclusiveAsync(() => SearchCore(axisName, safetyDistance, maxTravel), cancellationToken);
    }

    public SafetySample ReadSafetySample() => Exclusive(ReadSafetyCore);

    public bool? ReadDi(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Exclusive(() => ReadPoint(_inputs, name));
    }

    public bool? ReadDo(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Exclusive(() => ReadPoint(_outputs, name));
    }

    public IReadOnlyList<IoSample> ReadDigitalInputs() =>
        Exclusive(() => ReadIo(_config.DigitalInputs, _inputs));

    public IReadOnlyList<IoSample> ReadDigitalOutputs() =>
        Exclusive(() => ReadIo(_config.DigitalOutputs, _outputs));

    public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return HoldIoAsync(() => WriteDoCore(name, value), HoldDoWrites, cancellationToken);
    }

    private async Task<OperationResult> HoldIoAsync(
        Func<OperationResult> body,
        bool hold,
        CancellationToken cancellationToken)
    {
        if (hold && cancellationToken.CanBeCanceled)
        {
            try
            {
                await _heldIoReleased.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return OperationResult.Fail("已取消。");
            }
        }

        return await ExclusiveAsync(body, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>改已装载轴的回零方向、回零速度档、回零坐标或绝对值编码器标志。</summary>
    public void UpdateAxisInfo(string axisName, Func<AxisInfo, AxisInfo> update)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        ArgumentNullException.ThrowIfNull(update);
        lock (_gate)
        {
            var axes = _config.Axes.ToArray();
            var index = Array.FindIndex(axes, axis => string.Equals(axis.Name, axisName, StringComparison.Ordinal));
            if (index < 0)
            {
                throw new InvalidOperationException($"轴不存在：{axisName}");
            }

            axes[index] = update(axes[index]);
            _config = _config with { Axes = axes };
        }
    }

    /// <summary>连接之后改轴状态。再次连接会重建轴，脚本值清掉。</summary>
    public void SetAxisState(
        string axisName,
        double? commandPosition = null,
        double? encoderPosition = null,
        bool? homed = null,
        bool? moving = null,
        bool? alarm = null,
        bool? enabled = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        lock (_gate)
        {
            if (!_axes.TryGetValue(axisName, out var axis))
            {
                throw new InvalidOperationException($"轴不存在：{axisName}");
            }

            if (commandPosition is not null)
            {
                axis.Command = commandPosition.Value;
            }

            if (encoderPosition is not null)
            {
                axis.Encoder = encoderPosition.Value;
            }

            if (homed is not null)
            {
                axis.Homed = homed.Value;
            }

            if (moving is not null)
            {
                axis.Moving = moving.Value;
            }

            if (alarm is not null)
            {
                axis.Alarm = alarm.Value;
            }

            if (enabled is not null)
            {
                axis.Enabled = enabled.Value;
            }
        }
    }

    /// <summary>连接之后改逻辑输入。值是取反之后的逻辑值。</summary>
    public void SetInput(string name, bool value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate)
        {
            if (!_inputs.ContainsKey(name))
            {
                throw new InvalidOperationException($"输入不存在：{name}");
            }

            _inputs[name] = value;
        }
    }

    /// <summary>设置寻限位用的机械行程。打开 <see cref="AutoHitLimitsOnJog"/> 后点动会走到该端。</summary>
    public void SetStroke(string axisName, double min, double max)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        lock (_gate)
        {
            _strokes[axisName] = (min, max);
        }
    }

    public bool TryGetLastSearch(string axisName, out double safetyDistance, out double maxTravel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        lock (_gate)
        {
            if (_searches.TryGetValue(axisName, out var search))
            {
                safetyDistance = search.SafetyDistance;
                maxTravel = search.MaxTravel;
                return true;
            }
        }

        safetyDistance = 0;
        maxTravel = 0;
        return false;
    }

    private OperationResult ConnectCore()
    {
        if (_state == MotionConnectionState.Connected)
        {
            return OperationResult.Ok();
        }

        SetState(MotionConnectionState.Connecting);
        if (FailConnect)
        {
            _axes.Clear();
            _cylinders.Clear();
            _inputs.Clear();
            _outputs.Clear();
            _lastError = "连接失败。";
            SetState(MotionConnectionState.Failed);
            return OperationResult.Fail(_lastError);
        }

        RebuildRuntimes();
        _heartbeatFailures = 0;
        _lastError = null;
        SetState(MotionConnectionState.Connected);
        return OperationResult.Ok();
    }

    private OperationResult DisconnectCore()
    {
        if (_state == MotionConnectionState.Disconnected)
        {
            return OperationResult.Ok();
        }

        ClearMotion();
        _heartbeatFailures = 0;
        _lastError = null;
        SetState(MotionConnectionState.Disconnected);
        return OperationResult.Ok();
    }

    private OperationResult ResetCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return OperationResult.Fail("未连接，不能复位。");
        }

        SetState(MotionConnectionState.Resetting);
        if (HoldResetting)
        {
            return OperationResult.Ok();
        }

        ClearMotion();
        SetState(MotionConnectionState.Connected);
        return OperationResult.Ok();
    }

    public void CompleteReset()
    {
        lock (_gate)
        {
            if (_state != MotionConnectionState.Resetting)
            {
                return;
            }

            ClearMotion();
            HoldResetting = false;
            SetState(MotionConnectionState.Connected);
        }
    }

    public void FailLink()
    {
        lock (_gate)
        {
            ClearMotion();
            _lastError = "通讯连续失败，板卡已关闭。";
            SetState(MotionConnectionState.Failed);
        }
    }

    private void PulseCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return;
        }

        if (!FailHeartbeat)
        {
            _heartbeatFailures = 0;
            return;
        }

        _heartbeatFailures++;
        if (_heartbeatFailures < MotionLimits.LinkFailLimit)
        {
            return;
        }

        ClearMotion();
        _lastError = $"通讯连续失败 {MotionLimits.LinkFailLimit} 次，板卡已关闭。";
        SetState(MotionConnectionState.Failed);
    }

    private OperationResult HomeAxisCore(string axisName)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        if (axis.Moving)
        {
            return OperationResult.Fail("轴正在运动。");
        }

        if (FailAllHomes || AxesThatFailHome.Contains(axisName))
        {
            axis.Homed = false;
            axis.Moving = false;
            axis.Error = "回零失败。";
            return OperationResult.Fail(axis.Error);
        }

        axis.Homed = true;
        axis.Moving = false;
        axis.Error = null;
        return OperationResult.Ok();
    }

    private OperationResult HomeAxesCore(IReadOnlyList<string> axisNames)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        foreach (var axisName in axisNames)
        {
            if (string.IsNullOrWhiteSpace(axisName))
            {
                return OperationResult.Fail("轴不存在。");
            }

            var result = HomeAxisCore(axisName);
            if (!result.Success)
            {
                return result;
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult HomeGroupCore(string axisGroup)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var group = _config.AxisGroups.FirstOrDefault(item =>
            string.Equals(item.Name, axisGroup, StringComparison.Ordinal));
        if (group is null)
        {
            return OperationResult.Fail($"轴组不存在：{axisGroup}");
        }

        return HomeAxesCore(group.Axes);
    }

    private OperationResult MoveAbsoluteCore(string axisName, double position, string speedName, bool waitForInPosition)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        if (!TrySpeed(speedName, out var velocity, out failure))
        {
            return failure;
        }

        return MoveToCore(axisName, position, velocity, waitForInPosition);
    }

    private OperationResult MoveRelativeCore(string axisName, double distance, double velocity, bool waitForInPosition)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        if (!double.IsFinite(distance))
        {
            return OperationResult.Fail("距离无效。");
        }

        if (!waitForInPosition)
        {
            return MoveToCore(axisName, axis.Command, velocity, false);
        }

        return MoveToCore(axisName, axis.Command + distance, velocity, true);
    }

    private OperationResult MoveToCore(string axisName, double position, double velocity, bool waitForInPosition)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        if (!double.IsFinite(position))
        {
            return OperationResult.Fail("位置无效。");
        }

        if (!double.IsFinite(velocity) || velocity <= 0)
        {
            return OperationResult.Fail("速度必须大于 0。");
        }

        if (axis.Moving)
        {
            return OperationResult.Fail("轴正在运动。");
        }

        if (!waitForInPosition)
        {
            LastMoveVelocity = velocity;
            axis.Moving = true;
            return OperationResult.Ok();
        }

        var unreadable = FailIfStatusUnreadable(axis);
        if (!unreadable.Success)
        {
            return unreadable;
        }

        LastMoveVelocity = velocity;
        axis.Command = position;
        axis.Encoder = position;
        axis.Moving = false;
        axis.PositiveLimit = false;
        axis.NegativeLimit = false;
        axis.Error = null;
        if (_strokes.TryGetValue(axisName, out var stroke))
        {
            axis.PositiveLimit = position >= stroke.Max;
            axis.NegativeLimit = position <= stroke.Min;
        }

        return OperationResult.Ok();
    }

    private OperationResult JogCore(string axisName, JogDirection direction, double velocity)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        if (!double.IsFinite(velocity) || velocity <= 0)
        {
            return OperationResult.Fail("速度必须大于 0。");
        }

        if (axis.Moving)
        {
            return OperationResult.Fail("轴正在运动。");
        }

        axis.LastJog = direction;
        axis.Moving = true;
        LastJogVelocity = velocity;
        JogCalls.Add((axisName, direction, velocity));
        return OperationResult.Ok();
    }

    private OperationResult StopAxisCore(string axisName)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        StopAxisCalls++;
        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        if (UnconfirmedStopAxes.Contains(axisName))
        {
            throw new AxisStopUnconfirmedException(axisName);
        }

        var unreadable = FailIfStatusUnreadable(axis);
        if (!unreadable.Success)
        {
            return unreadable;
        }

        axis.Moving = false;
        axis.LastJog = null;
        axis.Error = null;
        return OperationResult.Ok();
    }

    private OperationResult StopAllCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        AxisStopUnconfirmedException? unconfirmed = null;
        OperationResult? failed = null;
        foreach (var axis in _config.Axes)
        {
            try
            {
                var result = StopAxisCore(axis.Name);
                if (!result.Success)
                {
                    failed ??= result;
                }
            }
            catch (AxisStopUnconfirmedException ex)
            {
                unconfirmed ??= ex;
            }
        }

        if (unconfirmed is not null)
        {
            throw unconfirmed;
        }

        return failed ?? OperationResult.Ok();
    }

    private OperationResult EmergencyStopCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        EmergencyStopCalls++;
        if (FailEmergencyStop)
        {
            return OperationResult.Fail("全轴急停失败。");
        }

        foreach (var axis in _axes.Values)
        {
            axis.Moving = false;
            axis.LastJog = null;
        }

        return OperationResult.Ok();
    }

    private OperationResult ClearAlarmCore(string axisName)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        axis.Alarm = false;
        axis.Error = null;
        return OperationResult.Ok();
    }

    private OperationResult EnableCore(string axisName)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        axis.Alarm = false;
        axis.Error = null;
        axis.Enabled = true;
        return OperationResult.Ok();
    }

    private OperationResult ClearPositionCore(string axisName)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        axis.Command = 0;
        axis.Encoder = 0;
        return OperationResult.Ok();
    }

    private OperationResult SetZeroCore(string axisName, bool persistAxisJson)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var axis = AxisCore(axisName);
        if (axis is null)
        {
            return MissingAxis(axisName);
        }

        if (axis.Info.HomeKind != AxisHomeKind.AbsoluteEncoder)
        {
            return OperationResult.Fail("只有绝对值编码器轴可以设零点。");
        }

        if (persistAxisJson)
        {
            var persisted = PersistAxisFile();
            if (!persisted.Success)
            {
                return persisted;
            }
        }

        axis.Command = 0;
        axis.Encoder = 0;
        return OperationResult.Ok();
    }

    private OperationResult ExtendCore(string cylinderName, bool waitForSensor) =>
        MoveCylinder(cylinderName, extend: true, waitForSensor);

    private OperationResult RetractCore(string cylinderName, bool waitForSensor) =>
        MoveCylinder(cylinderName, extend: false, waitForSensor);

    private OperationResult ActCore(string cylinderName)
    {
        var extended = ExtendCore(cylinderName, true);
        if (!extended.Success)
        {
            return extended;
        }

        return RetractCore(cylinderName, true);
    }

    private OperationResult CylindersOffCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        foreach (var cylinder in _cylinders.Values)
        {
            SetOutput(cylinder.Info.ExtendOutput, false);
            SetOutput(cylinder.Info.RetractOutput, false);
        }

        return OperationResult.Ok();
    }

    private OperationResult SearchCore(string axisName, double safetyDistance, double maxTravel)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        if (AxisCore(axisName) is null)
        {
            return MissingAxis(axisName);
        }

        if (!double.IsFinite(safetyDistance) || safetyDistance < 0)
        {
            return OperationResult.Fail("安全距离无效。");
        }

        if (!double.IsFinite(maxTravel) || maxTravel <= 0)
        {
            return OperationResult.Fail("最大寻找行程无效。");
        }

        if (FailSearch)
        {
            return OperationResult.Fail("寻限位失败。");
        }

        _searches[axisName] = (safetyDistance, maxTravel);
        return OperationResult.Ok();
    }

    private OperationResult WriteDoCore(string name, bool value)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var known = _outputs.ContainsKey(name)
            || _config.DigitalOutputs.Any(output => string.Equals(output.Name, name, StringComparison.Ordinal));
        if (!known)
        {
            return OperationResult.Fail($"输出不存在：{name}");
        }

        if (FailDoWrites.Contains(name))
        {
            return OperationResult.Fail($"写输出失败：{name}");
        }

        _outputs[name] = value;
        return OperationResult.Ok();
    }

    private OperationResult MoveCylinder(string cylinderName, bool extend, bool waitForSensor)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var cylinder = CylinderCore(cylinderName);
        if (cylinder is null)
        {
            return OperationResult.Fail($"气缸不存在：{cylinderName}");
        }

        if ((FailCylinderMoves || (FailCylinderExtend && extend)) && waitForSensor)
        {
            cylinder.Error = "气缸动作失败。";
            return OperationResult.Fail(cylinder.Error);
        }

        if (extend)
        {
            SetOutput(cylinder.Info.ExtendOutput, true);
            SetOutput(cylinder.Info.RetractOutput, false);
        }
        else
        {
            SetOutput(cylinder.Info.ExtendOutput, false);
            SetOutput(cylinder.Info.RetractOutput, true);
        }

        if (waitForSensor)
        {
            cylinder.Extended = extend;
            cylinder.Retracted = !extend;
            cylinder.Error = null;
        }

        return OperationResult.Ok();
    }

    private SafetySample ReadSafetyCore()
    {
        if (_state != MotionConnectionState.Connected || FailSafetyRead)
        {
            return new SafetySample { ReadFailed = true };
        }

        var inputs = _config.DigitalInputs;
        var circuitConfigured = inputs.Any(input =>
            string.Equals(input.Name, SafetyInputNames.SafetyCircuitStatus, StringComparison.Ordinal));
        var doorConfigured = inputs.Any(input => input.Func == DiFuncType.Door);
        var gratingConfigured = inputs.Any(input => input.Func == DiFuncType.Grating);
        var complete = InputsComplete(inputs, _config.IsDoorEnable, _config.IsGratingEnable);
        string? blocking = null;
        if (!complete)
        {
            blocking = "安全输入缺失";
        }
        else if (EmergencyStop)
        {
            blocking = "急停";
        }
        else if (circuitConfigured && SafetyCircuitOpen)
        {
            blocking = "安全回路断开";
        }
        else if (_config.IsDoorEnable && doorConfigured && DoorOpen)
        {
            blocking = "安全门未关闭";
        }
        else if (_config.IsGratingEnable && gratingConfigured && GratingBlocked)
        {
            blocking = "安全光栅被遮挡";
        }

        return new SafetySample
        {
            ReadFailed = false,
            InputsComplete = complete,
            BlockingReason = blocking,
            EmergencyStop = EmergencyStop,
            SafetyCircuitConfigured = circuitConfigured,
            SafetyCircuitOpen = circuitConfigured && SafetyCircuitOpen,
            Start = SafetyStart,
            Stop = SafetyStop,
            Reset = SafetyReset,
            DoorOpen = doorConfigured ? DoorOpen : null,
            OpenDoors = doorConfigured && DoorOpen && !DoorOpenWithoutNames
                ? inputs.Where(input => input.Func == DiFuncType.Door).Select(input => input.Name).ToArray()
                : [],
            GratingBlocked = gratingConfigured ? GratingBlocked : null,
            DoorShield = DoorShield,
            GratingShield = GratingShield,
        };
    }

    private string? SafetyWarningCore()
    {
        if (OverrideSafetyConfigWarning)
        {
            return SafetyConfigWarningOverride;
        }

        return InputsComplete(_config.DigitalInputs, _config.IsDoorEnable, _config.IsGratingEnable)
            ? null
            : "安全输入缺失";
    }

    private static bool InputsComplete(IReadOnlyList<DiInfo> inputs, bool doorEnable, bool gratingEnable)
    {
        var hasEStop = false;
        var hasCircuit = false;
        var hasDoor = false;
        var hasGrating = false;
        foreach (var input in inputs)
        {
            if (input.Func == DiFuncType.EStop)
            {
                hasEStop = true;
            }

            if (string.Equals(input.Name, SafetyInputNames.SafetyCircuitStatus, StringComparison.Ordinal))
            {
                hasCircuit = true;
            }

            if (input.Func == DiFuncType.Door)
            {
                hasDoor = true;
            }

            if (input.Func == DiFuncType.Grating)
            {
                hasGrating = true;
            }
        }

        if (!hasEStop && !hasCircuit)
        {
            return false;
        }

        if (doorEnable && !hasDoor)
        {
            return false;
        }

        if (gratingEnable && !hasGrating)
        {
            return false;
        }

        return true;
    }

    private OperationResult FailIfStatusUnreadable(AxisRuntime axis)
    {
        if (StatusReadFailures < MotionLimits.StatusReadFailureLimit)
        {
            return OperationResult.Ok();
        }

        axis.Moving = false;
        axis.LastJog = null;
        axis.Error = "到位状态连续读取失败。";
        return OperationResult.Fail(axis.Error);
    }

    private bool TrySpeed(string speedName, out double velocity, out OperationResult failure)
    {
        var speed = _config.Speeds.FirstOrDefault(item => string.Equals(item.Name, speedName, StringComparison.Ordinal));
        if (speed is null)
        {
            velocity = 0;
            failure = OperationResult.Fail($"速度档不存在：{speedName}");
            return false;
        }

        if (speed.MoveVel <= 0)
        {
            velocity = 0;
            failure = OperationResult.Fail($"速度档 {speedName} 的 MoveVel 必须大于 0。");
            return false;
        }

        velocity = speed.MoveVel;
        failure = OperationResult.Ok();
        return true;
    }

    private OperationResult PersistAxisFile()
    {
        if (string.IsNullOrWhiteSpace(HardwareDirectory))
        {
            return OperationResult.Fail("未配置硬件目录，不能写回 Axis.Json。");
        }

        var axisFile = Path.Combine(HardwareDirectory, ConfigHardwareFixture.AxisFileName);
        if (!File.Exists(axisFile))
        {
            return OperationResult.Fail("找不到 Axis.Json。");
        }

        try
        {
            var backupDir = Path.Combine(HardwareDirectory, "Backup");
            Directory.CreateDirectory(backupDir);
            var original = Path.Combine(backupDir, "Axis.Json.original");
            if (!File.Exists(original))
            {
                File.Copy(axisFile, original, overwrite: false);
            }

            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
            var rolling = Path.Combine(backupDir, $"Axis.Json.{stamp}");
            var suffix = 0;
            while (File.Exists(rolling))
            {
                suffix++;
                rolling = Path.Combine(backupDir, $"Axis.Json.{stamp}-{suffix}");
            }

            File.Copy(axisFile, rolling, overwrite: false);
            var stale = new DirectoryInfo(backupDir)
                .EnumerateFiles("Axis.Json.*")
                .Where(file => !file.Name.Equals("Axis.Json.original", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(file => file.Name, StringComparer.Ordinal)
                .Skip(10)
                .ToList();
            foreach (var extra in stale)
            {
                extra.Delete();
            }

            File.WriteAllBytes(axisFile, File.ReadAllBytes(axisFile));
            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail($"写回 Axis.Json 失败：{ex.Message}");
        }
    }

    private void RebuildRuntimes()
    {
        _axes.Clear();
        _cylinders.Clear();
        _inputs.Clear();
        _outputs.Clear();
        _searches.Clear();
        _strokes.Clear();

        var axisNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in _config.Axes)
        {
            if (string.IsNullOrWhiteSpace(info.Name) || !axisNames.Add(info.Name))
            {
                throw new InvalidOperationException($"轴名无效或重复：{info.Name}");
            }

            _axes.Add(info.Name, new AxisRuntime(info));
        }

        var cylinderNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in _config.Cylinders)
        {
            if (string.IsNullOrWhiteSpace(info.Name) || !cylinderNames.Add(info.Name))
            {
                throw new InvalidOperationException($"气缸名无效或重复：{info.Name}");
            }

            _cylinders.Add(info.Name, new CylinderRuntime(info));
        }

        foreach (var input in _config.DigitalInputs)
        {
            if (!string.IsNullOrWhiteSpace(input.Name))
            {
                _inputs[input.Name] = false;
            }
        }

        foreach (var output in _config.DigitalOutputs)
        {
            if (!string.IsNullOrWhiteSpace(output.Name))
            {
                _outputs[output.Name] = false;
            }
        }
    }

    private void ClearMotion()
    {
        foreach (var axis in _axes.Values)
        {
            axis.Homed = false;
            axis.Moving = false;
            axis.LastJog = null;
            axis.Enabled = false;
            axis.Alarm = false;
            axis.Error = null;
        }
    }

    private void SetOutput(string? name, bool value)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _outputs[name] = value;
    }

    private bool? ReadPoint(Dictionary<string, bool> points, string name)
    {
        if (_state != MotionConnectionState.Connected)
        {
            return null;
        }

        return points.TryGetValue(name, out var value) ? value : null;
    }

    private List<IoSample> ReadIo<T>(IReadOnlyList<T> configured, Dictionary<string, bool> points)
        where T : class
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        var samples = new List<IoSample>(configured.Count);
        foreach (var item in configured)
        {
            var (name, channel) = item switch
            {
                DiInfo input => (input.Name, input.Channel),
                DoInfo output => (output.Name, output.Channel),
                _ => throw new InvalidOperationException("未知的 IO 配置。"),
            };
            samples.Add(new IoSample
            {
                Name = name,
                Channel = channel,
                Value = points.TryGetValue(name, out var value) ? value : null,
            });
        }

        return samples;
    }

    private List<AxisStatus> ReadAxesCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        var statuses = new List<AxisStatus>(_config.Axes.Count);
        foreach (var info in _config.Axes)
        {
            if (_axes.TryGetValue(info.Name, out var axis))
            {
                ApplyJogLimits(axis);
                statuses.Add(axis.Snapshot());
            }
        }

        return statuses;
    }

    private List<CylinderStatus> ReadCylindersCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        var statuses = new List<CylinderStatus>(_config.Cylinders.Count);
        foreach (var info in _config.Cylinders)
        {
            if (_cylinders.TryGetValue(info.Name, out var cylinder))
            {
                statuses.Add(cylinder.Snapshot());
            }
        }

        return statuses;
    }

    private void ApplyJogLimits(AxisRuntime axis)
    {
        if (!AutoHitLimitsOnJog || !axis.Moving || axis.LastJog is null)
        {
            return;
        }

        if (!_strokes.TryGetValue(axis.Info.Name, out var stroke))
        {
            stroke = (-200, 200);
        }

        if (axis.LastJog == JogDirection.Positive)
        {
            axis.Command = stroke.Max;
            axis.Encoder = stroke.Max;
            axis.PositiveLimit = true;
            axis.NegativeLimit = false;
        }
        else
        {
            axis.Command = stroke.Min;
            axis.Encoder = stroke.Min;
            axis.PositiveLimit = false;
            axis.NegativeLimit = true;
        }
    }

    private AxisRuntime? AxisCore(string axisName) =>
        _axes.TryGetValue(axisName, out var axis) ? axis : null;

    private CylinderRuntime? CylinderCore(string cylinderName) =>
        _cylinders.TryGetValue(cylinderName, out var cylinder) ? cylinder : null;

    private bool RequireConnected(out OperationResult failure)
    {
        if (_state == MotionConnectionState.Connected)
        {
            failure = OperationResult.Ok();
            return true;
        }

        failure = OperationResult.Fail("未连接。");
        return false;
    }

    private static OperationResult MissingAxis(string axisName) =>
        OperationResult.Fail($"轴不存在：{axisName}");

    private void SetState(MotionConnectionState state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        ConnectionStateChanged?.Invoke(state);
    }

    private void Exclusive(Action body) =>
        Exclusive(() =>
        {
            body();
            return 0;
        });

    private T Exclusive<T>(Func<T> body)
    {
        _serial.Wait();
        var now = Interlocked.Increment(ref _active);
        try
        {
            lock (_gate)
            {
                if (now > _maxConcurrent)
                {
                    _maxConcurrent = now;
                }

                return body();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _active);
            _serial.Release();
        }
    }

    private async Task<OperationResult> ExclusiveAsync(Func<OperationResult> body, CancellationToken cancellationToken)
    {
        bool acquired;
        try
        {
            acquired = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail("已取消。");
        }

        if (!acquired)
        {
            return OperationResult.Fail("已取消。");
        }

        var now = Interlocked.Increment(ref _active);
        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return OperationResult.Fail("已取消。");
            }

            lock (_gate)
            {
                if (now > _maxConcurrent)
                {
                    _maxConcurrent = now;
                }

                return body();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _active);
            _serial.Release();
        }
    }

    private async Task<bool> AcquireAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _serial.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        try
        {
            TaskCompletionSource? entered;
            TaskCompletionSource? delay;
            lock (_gate)
            {
                entered = _driverEntered;
                _driverEntered = null;
                delay = _delayNext;
                _delayNext = null;
            }

            entered?.TrySetResult();
            if (delay is not null)
            {
                await delay.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        catch
        {
            _serial.Release();
            throw;
        }
    }

    private sealed class AxisRuntime(AxisInfo info)
    {
        public AxisInfo Info { get; } = info;

        public double Command { get; set; }

        public double Encoder { get; set; }

        public bool PositiveLimit { get; set; }

        public bool NegativeLimit { get; set; }

        public bool Origin { get; set; }

        public bool Alarm { get; set; }

        public bool Moving { get; set; }

        public bool Homed { get; set; }

        public bool Enabled { get; set; }

        public string? Error { get; set; }

        public JogDirection? LastJog { get; set; }

        public AxisStatus Snapshot() => new()
        {
            Name = Info.Name,
            CommandPosition = Command,
            EncoderPosition = Encoder,
            PositiveLimit = PositiveLimit,
            NegativeLimit = NegativeLimit,
            Origin = Origin,
            Alarm = Alarm,
            Moving = Moving,
            IsHomed = Homed,
            Enabled = Enabled,
            Error = Error,
        };
    }

    private sealed class CylinderRuntime(CylinderInfo info)
    {
        public CylinderInfo Info { get; } = info;

        public bool? Retracted { get; set; } = true;

        public bool? Extended { get; set; } = false;

        public string? Error { get; set; }

        public CylinderStatus Snapshot() => new()
        {
            Name = Info.Name,
            Retracted = Retracted,
            Extended = Extended,
            Error = Error,
        };
    }
}
