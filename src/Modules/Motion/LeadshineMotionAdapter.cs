using System.Globalization;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Modules.Motion;

/// <summary>
/// BAC / SMC 走 LTSMC，EMC 走 LTDMC。驱动调用全部进入同一队列。
/// 回零超时 120 秒，气缸传感器等待 5 秒。IO 低电平有效，再叠加 ValueNegation。
/// </summary>
public sealed class LeadshineMotionAdapter : IMotionAdapter
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly MotionConfigProjection EmptyConfig = new();
    private const double DefaultAccelSeconds = 0.1;
    private const ushort HomeSuccess = 0;

    private readonly HardwareConfig _hardware;
    private readonly ILeadshineDriver _driver;
    private readonly TimeProvider _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly DriverCallQueue _queue = new();
    private readonly Dictionary<string, AxisRuntime> _axes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cylinderErrors = new(StringComparer.Ordinal);

    private MotionConnectionState _state = MotionConnectionState.Disconnected;
    private string? _lastError;
    private int _heartbeatFailures;

    internal LeadshineMotionAdapter(
        HardwareConfig hardware,
        ILeadshineDriver driver,
        TimeProvider clock,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        _hardware = hardware;
        _driver = driver;
        _clock = clock;
        _delay = delay;
        foreach (var axis in hardware.Axes)
        {
            _axes[axis.Name] = new AxisRuntime(axis);
        }
    }

    internal int MaxConcurrentDriverCalls => _queue.MaxConcurrent;

    internal HardwareConfig Hardware => _hardware;

    public MotionConnectionState ConnectionState => _queue.Invoke(() => _state);

    public string? LastError => _queue.Invoke(() => _lastError);

    public string? SafetyConfigWarning => SafetyWarning();

    public MotionConfigProjection Config =>
        _queue.Invoke(() => _state == MotionConnectionState.Connected ? _hardware.ToProjection() : EmptyConfig);

    public event Action<MotionConnectionState>? ConnectionStateChanged;

    public Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default) =>
        RunAsync(ConnectCore, cancellationToken);

    public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
        RunAsync(DisconnectCore, cancellationToken);

    public Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default) =>
        RunAsync(ResetCore, cancellationToken);

    public void PulseHeartbeat() => _queue.Invoke(PulseCore);

    public AxisStatus? GetAxisStatus(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return _queue.Invoke(() => ReadAxisStatusCore(axisName));
    }

    public IReadOnlyList<AxisStatus> ReadAxisStatuses() =>
        _queue.Invoke(ReadAxisStatusesCore);

    public string? GetAxisError(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return _queue.Invoke(() => _axes.TryGetValue(axisName, out var axis) ? axis.Error : null);
    }

    public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => ClearAlarmCore(axisName), cancellationToken);
    }

    public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => EnableCore(axisName), cancellationToken);
    }

    public Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => HomeAxisCore(axisName, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> HomeAxesAsync(
        IReadOnlyList<string> axisNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(axisNames);
        return RunAsync(() => HomeAxesCore(axisNames, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisGroup);
        return RunAsync(() => HomeGroupCore(axisGroup, cancellationToken), cancellationToken);
    }

    public bool IsAxisHomed(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return _queue.Invoke(() =>
            _state == MotionConnectionState.Connected
            && _axes.TryGetValue(axisName, out var axis)
            && axis.Homed);
    }

    public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => ClearPositionCore(axisName), cancellationToken);
    }

    public Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => SetZeroCore(axisName, persistAxisJson), cancellationToken);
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
        return RunAsync(() => MoveAbsoluteCore(axisName, position, speedName, waitForInPosition, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> MoveAbsoluteAtVelocityAsync(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => MoveToCore(axisName, position, velocity, waitForInPosition, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> MoveRelativeAtVelocityAsync(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => MoveRelativeCore(axisName, distance, velocity, waitForInPosition, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> JogAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => JogCore(axisName, direction, velocity), cancellationToken);
    }

    public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => StopAxisCore(axisName, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default) =>
        RunAsync(() => StopAllCore(cancellationToken), cancellationToken);

    public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default) =>
        RunAsync(EmergencyStopCore, cancellationToken);

    public CylinderStatus? GetCylinderStatus(string cylinderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return _queue.Invoke(() => ReadCylinderCore(cylinderName));
    }

    public IReadOnlyList<CylinderStatus> ReadCylinderStatuses() =>
        _queue.Invoke(ReadCylindersCore);

    public string? GetCylinderError(string cylinderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return _queue.Invoke(() => _cylinderErrors.TryGetValue(cylinderName, out var error) ? error : null);
    }

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return RunAsync(() => MoveCylinderCore(cylinderName, extend: true, waitForSensor, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return RunAsync(() => MoveCylinderCore(cylinderName, extend: false, waitForSensor, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return RunAsync(() => ActCylinderCore(cylinderName, cancellationToken), cancellationToken);
    }

    public Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default) =>
        RunAsync(CylindersOffCore, cancellationToken);

    public Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => SearchLimitCore(axisName, safetyDistance, maxTravel, cancellationToken), cancellationToken);
    }

    public SafetySample ReadSafetySample() => _queue.Invoke(ReadSafetyCore);

    public bool? ReadDi(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _queue.Invoke(() => ReadDiCore(name));
    }

    public bool? ReadDo(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _queue.Invoke(() => ReadDoCore(name));
    }

    public IReadOnlyList<IoSample> ReadDigitalInputs() => _queue.Invoke(ReadInputsCore);

    public IReadOnlyList<IoSample> ReadDigitalOutputs() => _queue.Invoke(ReadOutputsCore);

    public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return RunAsync(() => WriteDoCore(name, value), cancellationToken);
    }

    private OperationResult ConnectCore()
    {
        if (_state == MotionConnectionState.Connected)
        {
            return OperationResult.Ok();
        }

        SetState(MotionConnectionState.Connecting);
        var init = _driver.BoardInit(_hardware.CardNo, _hardware.Ip);
        if (init != 0)
        {
            return FailConnect($"打开板卡失败，错误码 {init}。");
        }

        foreach (var axis in _hardware.Axes)
        {
            var equiv = _driver.SetEquiv(_hardware.CardNo, (ushort)axis.Channel, axis.Equiv);
            if (equiv != 0)
            {
                _driver.BoardClose(_hardware.CardNo);
                return FailConnect($"设置轴 {axis.Name} 脉冲当量失败，错误码 {equiv}。");
            }
        }

        var shields = WriteShieldOutputs();
        if (!shields.Success)
        {
            _driver.BoardClose(_hardware.CardNo);
            return FailConnect(shields.Message);
        }

        foreach (var axis in _axes.Values)
        {
            axis.ResetRuntime();
        }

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

        CloseBoard();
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
        ClearHomes();
        var reset = _driver.BoardReset(_hardware.CardNo);
        if (reset != 0)
        {
            CloseBoard();
            _lastError = $"复位板卡失败，错误码 {reset}。";
            SetState(MotionConnectionState.Failed);
            return OperationResult.Fail(_lastError);
        }

        var init = _driver.BoardInit(_hardware.CardNo, _hardware.Ip);
        if (init != 0)
        {
            CloseBoard();
            _lastError = $"复位后重新打开板卡失败，错误码 {init}。";
            SetState(MotionConnectionState.Failed);
            return OperationResult.Fail(_lastError);
        }

        foreach (var axis in _hardware.Axes)
        {
            _driver.SetEquiv(_hardware.CardNo, (ushort)axis.Channel, axis.Equiv);
        }

        var shields = WriteShieldOutputs();
        if (!shields.Success)
        {
            CloseBoard();
            _lastError = shields.Message;
            SetState(MotionConnectionState.Failed);
            return shields;
        }

        _heartbeatFailures = 0;
        _lastError = null;
        SetState(MotionConnectionState.Connected);
        return OperationResult.Ok();
    }

    private void PulseCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return;
        }

        if (_driver.ProbeLink(_hardware.CardNo))
        {
            _heartbeatFailures = 0;
            return;
        }

        _heartbeatFailures++;
        if (_heartbeatFailures < MotionLimits.LinkFailLimit)
        {
            return;
        }

        CloseBoard();
        _lastError = $"通讯连续失败 {MotionLimits.LinkFailLimit} 次，板卡已关闭。";
        SetState(MotionConnectionState.Failed);
    }

    private async Task<OperationResult> HomeAxisCore(string axisName, CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        axis.Homed = false;
        axis.Error = null;
        try
        {
            var started = StartHome(axis);
            if (!started.Success)
            {
                axis.Error = started.Message;
                return started;
            }

            if (axis.Config.HomeKind != AxisHomeKind.AbsoluteEncoder)
            {
                var waited = await WaitHomeAsync(axis, cancellationToken).ConfigureAwait(false);
                if (!waited.Success)
                {
                    StopQuiet(axis);
                    axis.Homed = false;
                    axis.Error = waited.Message;
                    return waited;
                }
            }

            axis.Homed = true;
            axis.Error = null;
            return OperationResult.Ok();
        }
        catch (OperationCanceledException)
        {
            StopQuiet(axis);
            axis.Homed = false;
            axis.Error = "回零已取消。";
            return OperationResult.Fail(axis.Error);
        }
    }

    private OperationResult StartHome(AxisRuntime axis)
    {
        var channel = (ushort)axis.Config.Channel;
        switch (axis.Config.HomeKind)
        {
            case AxisHomeKind.AbsoluteEncoder:
                var pos = _driver.SetPositionUnit(_hardware.CardNo, channel, 0);
                var enc = _driver.SetEncoderUnit(_hardware.CardNo, channel, 0);
                return pos == 0 && enc == 0
                    ? OperationResult.Ok()
                    : OperationResult.Fail($"绝对值轴 {axis.Config.Name} 设零失败。");

            case AxisHomeKind.EtherCatServo:
                var profile = _driver.SetBusHomeProfile(
                    _hardware.CardNo,
                    channel,
                    axis.Config.HomeMode,
                    5,
                    20,
                    DefaultAccelSeconds,
                    DefaultAccelSeconds,
                    0);
                if (profile != 0)
                {
                    return OperationResult.Fail($"EtherCAT 轴 {axis.Config.Name} 设置回零参数失败。");
                }

                return _driver.BusHomeMove(_hardware.CardNo, channel) == 0
                    ? OperationResult.Ok()
                    : OperationResult.Fail($"EtherCAT 轴 {axis.Config.Name} 启动回零失败。");

            default:
                var mode = _driver.SetHomeMode(
                    _hardware.CardNo,
                    channel,
                    axis.Config.HomeDirection,
                    0,
                    axis.Config.HomeMode,
                    0);
                var homeProfile = _driver.SetHomeProfileUnit(
                    _hardware.CardNo,
                    channel,
                    5,
                    20,
                    DefaultAccelSeconds,
                    DefaultAccelSeconds);
                if (mode != 0 || homeProfile != 0)
                {
                    return OperationResult.Fail($"脉冲轴 {axis.Config.Name} 设置回零参数失败。");
                }

                return _driver.HomeMove(_hardware.CardNo, channel) == 0
                    ? OperationResult.Ok()
                    : OperationResult.Fail($"脉冲轴 {axis.Config.Name} 启动回零失败。");
        }
    }

    private async Task<OperationResult> WaitHomeAsync(AxisRuntime axis, CancellationToken cancellationToken)
    {
        var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(MotionLimits.HomeTimeoutSeconds);
        var readFailures = 0;
        while (_clock.GetUtcNow() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var done = _driver.CheckDone(_hardware.CardNo, (ushort)axis.Config.Channel);
            if (done < 0)
            {
                readFailures++;
                if (readFailures >= MotionLimits.StatusReadFailureLimit)
                {
                    return OperationResult.Fail($"轴 {axis.Config.Name} 回零状态连续读取失败。");
                }
            }
            else
            {
                readFailures = 0;
                if (done == 1)
                {
                    ushort state = 1;
                    var result = _driver.GetHomeResult(_hardware.CardNo, (ushort)axis.Config.Channel, out state);
                    if (axis.Config.HomeKind == AxisHomeKind.EtherCatServo && result != 0)
                    {
                        return OperationResult.Ok();
                    }

                    if (result != 0)
                    {
                        return OperationResult.Fail($"轴 {axis.Config.Name} 读取回零结果失败。");
                    }

                    return state == HomeSuccess
                        ? OperationResult.Ok()
                        : OperationResult.Fail($"轴 {axis.Config.Name} 回零失败。");
                }
            }

            await _delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return OperationResult.Fail($"轴 {axis.Config.Name} 回零超时。");
    }

    private async Task<OperationResult> HomeAxesCore(IReadOnlyList<string> axisNames, CancellationToken cancellationToken)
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

            var result = await HomeAxisCore(axisName, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                return result;
            }
        }

        return OperationResult.Ok();
    }

    private Task<OperationResult> HomeGroupCore(string axisGroup, CancellationToken cancellationToken)
    {
        var group = _hardware.AxisGroups.FirstOrDefault(item =>
            string.Equals(item.Name, axisGroup, StringComparison.Ordinal));
        if (group is null)
        {
            return Task.FromResult(OperationResult.Fail($"轴组不存在：{axisGroup}"));
        }

        return HomeAxesCore(group.Axes, cancellationToken);
    }

    private async Task<OperationResult> MoveAbsoluteCore(
        string axisName,
        double position,
        string speedName,
        bool waitForInPosition,
        CancellationToken cancellationToken)
    {
        var speed = _hardware.Speeds.FirstOrDefault(item => string.Equals(item.Name, speedName, StringComparison.Ordinal));
        if (speed is null)
        {
            return OperationResult.Fail($"速度档不存在：{speedName}");
        }

        if (speed.MoveVel <= 0)
        {
            return OperationResult.Fail($"速度档 {speedName} 的 MoveVel 必须大于 0。");
        }

        return await MoveToCore(axisName, position, speed.MoveVel, waitForInPosition, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> MoveRelativeCore(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken)
    {
        if (!TryAxis(axisName, out var axis, out var failure))
        {
            return failure;
        }

        if (!double.IsFinite(distance))
        {
            return OperationResult.Fail("距离无效。");
        }

        if (!TryReadPosition(axis, out var current, out failure))
        {
            return failure;
        }

        return await MoveToCore(axisName, current + distance, velocity, waitForInPosition, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> MoveToCore(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        if (!double.IsFinite(position))
        {
            return OperationResult.Fail("位置无效。");
        }

        if (!double.IsFinite(velocity) || velocity <= 0)
        {
            return OperationResult.Fail("速度必须大于 0。");
        }

        var channel = (ushort)axis.Config.Channel;
        var profile = _driver.SetProfileUnit(
            _hardware.CardNo,
            channel,
            Math.Min(velocity, 1),
            velocity,
            DefaultAccelSeconds,
            DefaultAccelSeconds,
            0);
        if (profile != 0)
        {
            return FailAxis(axis, $"设置速度失败，错误码 {profile}。");
        }

        var move = _driver.PmoveUnit(_hardware.CardNo, channel, position, 1);
        if (move != 0)
        {
            return FailAxis(axis, $"下发运动失败，错误码 {move}。");
        }

        if (!waitForInPosition)
        {
            return OperationResult.Ok();
        }

        return await WaitDoneAsync(axis, MotionLimits.MoveTimeoutSeconds, cancellationToken).ConfigureAwait(false);
    }

    private OperationResult JogCore(string axisName, JogDirection direction, double velocity)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        if (!double.IsFinite(velocity) || velocity <= 0)
        {
            return OperationResult.Fail("速度必须大于 0。");
        }

        var channel = (ushort)axis.Config.Channel;
        var profile = _driver.SetProfileUnit(
            _hardware.CardNo,
            channel,
            Math.Min(velocity, 1),
            velocity,
            DefaultAccelSeconds,
            DefaultAccelSeconds,
            0);
        if (profile != 0)
        {
            return FailAxis(axis, $"设置点动速度失败，错误码 {profile}。");
        }

        var dir = direction == JogDirection.Positive ? (ushort)1 : (ushort)0;
        return _driver.Vmove(_hardware.CardNo, channel, dir) == 0
            ? OperationResult.Ok()
            : FailAxis(axis, "点动失败。");
    }

    private async Task<OperationResult> StopAxisCore(string axisName, CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        if (_driver.Stop(_hardware.CardNo, (ushort)axis.Config.Channel, 0) != 0)
        {
            throw new AxisStopUnconfirmedException(axisName, $"轴 {axisName} 减速停被拒绝。");
        }

        var waited = await WaitDoneAsync(axis, MotionLimits.MoveTimeoutSeconds, cancellationToken).ConfigureAwait(false);
        if (!waited.Success)
        {
            throw new AxisStopUnconfirmedException(axisName);
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> StopAllCore(CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        foreach (var axis in _hardware.Axes)
        {
            var result = await StopAxisCore(axis.Name, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                return result;
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult EmergencyStopCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        return _driver.EmergencyStop(_hardware.CardNo) == 0
            ? OperationResult.Ok()
            : OperationResult.Fail("全轴急停失败。");
    }

    private OperationResult ClearAlarmCore(string axisName)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        axis.Error = null;
        return OperationResult.Ok();
    }

    private OperationResult EnableCore(string axisName)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        axis.Error = null;
        return _driver.WriteServo(_hardware.CardNo, (ushort)axis.Config.Channel, 1) == 0
            ? OperationResult.Ok()
            : FailAxis(axis, "使能失败。");
    }

    private OperationResult ClearPositionCore(string axisName)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        var channel = (ushort)axis.Config.Channel;
        var pos = _driver.SetPositionUnit(_hardware.CardNo, channel, 0);
        var enc = _driver.SetEncoderUnit(_hardware.CardNo, channel, 0);
        return pos == 0 && enc == 0 ? OperationResult.Ok() : FailAxis(axis, "清除位置失败。");
    }

    private OperationResult SetZeroCore(string axisName, bool persistAxisJson)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        if (axis.Config.HomeKind != AxisHomeKind.AbsoluteEncoder)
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

        return ClearPositionCore(axisName);
    }

    private async Task<OperationResult> MoveCylinderCore(
        string cylinderName,
        bool extend,
        bool waitForSensor,
        CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var cylinder = _hardware.Cylinders.FirstOrDefault(item =>
            string.Equals(item.Name, cylinderName, StringComparison.Ordinal));
        if (cylinder is null)
        {
            return OperationResult.Fail($"气缸不存在：{cylinderName}");
        }

        var written = WriteCylinderOutputs(cylinder, extend);
        if (!written.Success)
        {
            _cylinderErrors[cylinderName] = written.Message;
            return written;
        }

        if (!waitForSensor)
        {
            _cylinderErrors.Remove(cylinderName);
            return OperationResult.Ok();
        }

        var waited = await WaitCylinderAsync(cylinder, extend, cancellationToken).ConfigureAwait(false);
        if (!waited.Success)
        {
            _cylinderErrors[cylinderName] = waited.Message;
        }
        else
        {
            _cylinderErrors.Remove(cylinderName);
        }

        return waited;
    }

    private async Task<OperationResult> ActCylinderCore(string cylinderName, CancellationToken cancellationToken)
    {
        var extended = await MoveCylinderCore(cylinderName, extend: true, waitForSensor: true, cancellationToken)
            .ConfigureAwait(false);
        if (!extended.Success)
        {
            return extended;
        }

        return await MoveCylinderCore(cylinderName, extend: false, waitForSensor: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OperationResult> WaitCylinderAsync(
        CylinderInfo cylinder,
        bool extend,
        CancellationToken cancellationToken)
    {
        var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(MotionLimits.CylinderTimeoutSeconds);
        while (_clock.GetUtcNow() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extended = ReadNamedDi(cylinder.ExtendInput);
            var retracted = ReadNamedDi(cylinder.RetractInput);
            if (extend && extended == true && retracted != true)
            {
                return OperationResult.Ok();
            }

            if (!extend && retracted == true && extended != true)
            {
                return OperationResult.Ok();
            }

            await _delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        return OperationResult.Fail($"气缸 {cylinder.Name} 动作超时。");
    }

    private OperationResult CylindersOffCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        foreach (var cylinder in _hardware.Cylinders)
        {
            if (!string.IsNullOrWhiteSpace(cylinder.ExtendOutput))
            {
                var off = WriteDoCore(cylinder.ExtendOutput, false);
                if (!off.Success)
                {
                    return off;
                }
            }

            if (!string.IsNullOrWhiteSpace(cylinder.RetractOutput))
            {
                var off = WriteDoCore(cylinder.RetractOutput, false);
                if (!off.Success)
                {
                    return off;
                }
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult WriteCylinderOutputs(CylinderInfo cylinder, bool extend)
    {
        if (extend)
        {
            if (!string.IsNullOrWhiteSpace(cylinder.RetractOutput))
            {
                var retract = WriteDoCore(cylinder.RetractOutput, false);
                if (!retract.Success)
                {
                    return retract;
                }
            }

            if (!string.IsNullOrWhiteSpace(cylinder.ExtendOutput))
            {
                return WriteDoCore(cylinder.ExtendOutput, true);
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(cylinder.ExtendOutput))
            {
                var extendOff = WriteDoCore(cylinder.ExtendOutput, false);
                if (!extendOff.Success)
                {
                    return extendOff;
                }
            }

            if (!string.IsNullOrWhiteSpace(cylinder.RetractOutput))
            {
                return WriteDoCore(cylinder.RetractOutput, true);
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> SearchLimitCore(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        if (!axis.Homed)
        {
            return OperationResult.Fail("未回零，不能寻限位。");
        }

        if (!double.IsFinite(safetyDistance) || safetyDistance < 0)
        {
            return OperationResult.Fail("安全距离无效。");
        }

        if (!double.IsFinite(maxTravel) || maxTravel <= 0)
        {
            return OperationResult.Fail("最大寻找行程无效。");
        }

        if (!TryReadPosition(axis, out var start, out failure))
        {
            return failure;
        }

        var jog = JogCore(axisName, JogDirection.Positive, 10);
        if (!jog.Success)
        {
            return jog;
        }

        var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(MotionLimits.MoveTimeoutSeconds);
        var hit = false;
        while (_clock.GetUtcNow() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var io = _driver.AxisIoStatus(_hardware.CardNo, (ushort)axis.Config.Channel);
            if ((io & (1u << 3)) != 0)
            {
                hit = true;
                break;
            }

            if (TryReadPosition(axis, out var now, out _) && Math.Abs(now - start) >= maxTravel)
            {
                break;
            }

            await _delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        await StopAxisCore(axisName, cancellationToken).ConfigureAwait(false);
        if (!hit)
        {
            return OperationResult.Fail($"轴 {axisName} 未找到正限位。");
        }

        if (!TryReadPosition(axis, out var limit, out failure))
        {
            return failure;
        }

        return await MoveToCore(axisName, limit - safetyDistance, 10, true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult> WaitDoneAsync(AxisRuntime axis, int timeoutSeconds, CancellationToken cancellationToken)
    {
        var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(timeoutSeconds);
        var readFailures = 0;
        while (_clock.GetUtcNow() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var done = _driver.CheckDone(_hardware.CardNo, (ushort)axis.Config.Channel);
            if (done < 0)
            {
                readFailures++;
                if (readFailures >= MotionLimits.StatusReadFailureLimit)
                {
                    StopQuiet(axis);
                    return FailAxis(axis, "到位状态连续读取失败。");
                }
            }
            else
            {
                readFailures = 0;
                if (done == 1)
                {
                    axis.Error = null;
                    return OperationResult.Ok();
                }
            }

            await _delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        StopQuiet(axis);
        return FailAxis(axis, "运动超时。");
    }

    private AxisStatus? ReadAxisStatusCore(string axisName)
    {
        if (_state != MotionConnectionState.Connected || !_axes.TryGetValue(axisName, out var axis))
        {
            return null;
        }

        var channel = (ushort)axis.Config.Channel;
        double command = 0;
        double encoder = 0;
        _driver.GetPositionUnit(_hardware.CardNo, channel, out command);
        _driver.GetEncoderUnit(_hardware.CardNo, channel, out encoder);
        var io = _driver.AxisIoStatus(_hardware.CardNo, channel);
        var moving = _driver.CheckDone(_hardware.CardNo, channel) == 0;
        var enabled = _driver.ReadServo(_hardware.CardNo, channel) == 1;
        return new AxisStatus
        {
            Name = axis.Config.Name,
            CommandPosition = command,
            EncoderPosition = encoder,
            Alarm = (io & 1u) != 0,
            PositiveLimit = (io & (1u << 3)) != 0,
            NegativeLimit = (io & (1u << 4)) != 0,
            Origin = (io & (1u << 5)) != 0,
            Moving = moving,
            IsHomed = axis.Homed,
            Enabled = enabled,
            Error = axis.Error,
        };
    }

    private List<AxisStatus> ReadAxisStatusesCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        var list = new List<AxisStatus>(_hardware.Axes.Count);
        foreach (var axis in _hardware.Axes)
        {
            var status = ReadAxisStatusCore(axis.Name);
            if (status is not null)
            {
                list.Add(status);
            }
        }

        return list;
    }

    private CylinderStatus? ReadCylinderCore(string cylinderName)
    {
        if (_state != MotionConnectionState.Connected)
        {
            return null;
        }

        var cylinder = _hardware.Cylinders.FirstOrDefault(item =>
            string.Equals(item.Name, cylinderName, StringComparison.Ordinal));
        if (cylinder is null)
        {
            return null;
        }

        return new CylinderStatus
        {
            Name = cylinder.Name,
            Extended = ReadNamedDi(cylinder.ExtendInput),
            Retracted = ReadNamedDi(cylinder.RetractInput),
            Error = _cylinderErrors.TryGetValue(cylinder.Name, out var error) ? error : null,
        };
    }

    private List<CylinderStatus> ReadCylindersCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        var list = new List<CylinderStatus>(_hardware.Cylinders.Count);
        foreach (var cylinder in _hardware.Cylinders)
        {
            var status = ReadCylinderCore(cylinder.Name);
            if (status is not null)
            {
                list.Add(status);
            }
        }

        return list;
    }

    private SafetySample ReadSafetyCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return new SafetySample { ReadFailed = true };
        }

        try
        {
            var inputs = _hardware.DigitalInputs;
            bool? ReadFunc(DiFuncType func)
            {
                var input = inputs.FirstOrDefault(item => item.Func == func);
                return input is null ? null : ReadDiCore(input.Name);
            }

            var circuit = inputs.FirstOrDefault(item =>
                string.Equals(item.Name, SafetyInputNames.SafetyCircuitStatus, StringComparison.Ordinal));
            var eStop = ReadFunc(DiFuncType.EStop) ?? false;
            var circuitOpen = circuit is not null && ReadDiCore(circuit.Name) != true;
            var complete = InputsComplete();
            string? blocking = null;
            if (!complete)
            {
                blocking = "安全输入缺失";
            }
            else if (eStop)
            {
                blocking = "急停";
            }
            else if (circuit is not null && circuitOpen)
            {
                blocking = "安全回路断开";
            }

            return new SafetySample
            {
                ReadFailed = false,
                InputsComplete = complete,
                BlockingReason = blocking,
                EmergencyStop = eStop,
                SafetyCircuitConfigured = circuit is not null,
                SafetyCircuitOpen = circuit is not null && circuitOpen,
                Start = ReadFunc(DiFuncType.Start) ?? false,
                Stop = ReadFunc(DiFuncType.Stop) ?? false,
                Reset = ReadFunc(DiFuncType.Reset) ?? false,
                DoorOpen = ReadFunc(DiFuncType.Door) is { } door ? !door : null,
                GratingBlocked = ReadFunc(DiFuncType.Grating) is { } grating ? !grating : null,
                DoorShield = ReadNamedDo(ShieldOutputs.SafetyDoorShielding) ?? false,
                GratingShield = ReadNamedDo(ShieldOutputs.GratingShielding) ?? false,
            };
        }
        catch (Exception)
        {
            return new SafetySample { ReadFailed = true };
        }
    }

    private bool? ReadDiCore(string name)
    {
        if (_state != MotionConnectionState.Connected)
        {
            return null;
        }

        var input = _hardware.DigitalInputs.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.Ordinal));
        if (input is null)
        {
            return null;
        }

        var raw = _driver.ReadInBit(_hardware.CardNo, (ushort)input.Channel);
        if (raw is not (0 or 1))
        {
            return null;
        }

        return ToLogical(raw == 0, input.ValueNegation);
    }

    private bool? ReadDoCore(string name)
    {
        if (_state != MotionConnectionState.Connected)
        {
            return null;
        }

        return ReadNamedDo(name);
    }

    private bool? ReadNamedDo(string name)
    {
        var output = _hardware.DigitalOutputs.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.Ordinal));
        if (output is null)
        {
            return null;
        }

        var raw = _driver.ReadOutBit(_hardware.CardNo, (ushort)output.Channel);
        if (raw is not (0 or 1))
        {
            return null;
        }

        return ToLogical(raw == 0, output.ValueNegation);
    }

    private bool? ReadNamedDi(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : ReadDiCore(name);

    private List<IoSample> ReadInputsCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        return _hardware.DigitalInputs.Select(input => new IoSample
        {
            Name = input.Name,
            Channel = input.Channel,
            Value = ReadDiCore(input.Name),
        }).ToList();
    }

    private List<IoSample> ReadOutputsCore()
    {
        if (_state != MotionConnectionState.Connected)
        {
            return [];
        }

        return _hardware.DigitalOutputs.Select(output => new IoSample
        {
            Name = output.Name,
            Channel = output.Channel,
            Value = ReadNamedDo(output.Name),
        }).ToList();
    }

    private OperationResult WriteDoCore(string name, bool value)
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        var output = _hardware.DigitalOutputs.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.Ordinal));
        if (output is null)
        {
            return OperationResult.Fail($"输出不存在：{name}");
        }

        return WriteChannel(output.Channel, value, output.ValueNegation)
            ? OperationResult.Ok()
            : OperationResult.Fail($"写输出失败：{name}");
    }

    private OperationResult WriteShieldOutputs()
    {
        var door = _hardware.DigitalOutputs.FirstOrDefault(item =>
            string.Equals(item.Name, ShieldOutputs.SafetyDoorShielding, StringComparison.Ordinal));
        if (door is not null)
        {
            var written = WriteChannel(door.Channel, !_hardware.IsDoorEnable, door.ValueNegation);
            if (!written)
            {
                return OperationResult.Fail("写入安全门屏蔽输出失败。");
            }
        }

        var grating = _hardware.DigitalOutputs.FirstOrDefault(item =>
            string.Equals(item.Name, ShieldOutputs.GratingShielding, StringComparison.Ordinal));
        if (grating is not null)
        {
            var written = WriteChannel(grating.Channel, !_hardware.IsGratingEnable, grating.ValueNegation);
            if (!written)
            {
                return OperationResult.Fail("写入光栅屏蔽输出失败。");
            }
        }

        return OperationResult.Ok();
    }

    private bool WriteChannel(int channel, bool logical, bool negation)
    {
        var physicalHigh = PhysicalHigh(logical, negation);
        var port = (ushort)(channel / 32);
        var bit = channel % 32;
        var mask = 1u << bit;
        var value = physicalHigh ? mask : 0u;
        return _driver.WriteOutPortMasked(_hardware.CardNo, port, mask, value) == 0;
    }

    private static bool ToLogical(bool lowActiveRaw, bool negation) => lowActiveRaw ^ negation;

    private static bool PhysicalHigh(bool logical, bool negation)
    {
        var lowActive = logical ^ negation;
        return !lowActive;
    }

    private OperationResult PersistAxisFile()
    {
        var axisFile = HardwareConfigReader.FindFile(_hardware.Directory, HardwareConfigReader.AxisFileName);
        if (axisFile is null)
        {
            return OperationResult.Fail("找不到 Axis.Json。");
        }

        try
        {
            var backupDir = Path.Combine(_hardware.Directory, "Backup");
            Directory.CreateDirectory(backupDir);
            var original = Path.Combine(backupDir, "Axis.Json.original");
            if (!File.Exists(original))
            {
                File.Copy(axisFile, original, overwrite: false);
            }

            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
            var rolling = Path.Combine(backupDir, $"Axis.Json.{stamp}");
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

            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail($"写回 Axis.Json 失败：{ex.Message}");
        }
    }

    private string? SafetyWarning()
    {
        return InputsComplete() ? null : "安全输入缺失";
    }

    private bool InputsComplete()
    {
        var inputs = _hardware.DigitalInputs;
        var hasEStop = inputs.Any(input => input.Func == DiFuncType.EStop);
        var hasCircuit = inputs.Any(input =>
            string.Equals(input.Name, SafetyInputNames.SafetyCircuitStatus, StringComparison.Ordinal));
        if (!hasEStop && !hasCircuit)
        {
            return false;
        }

        if (_hardware.IsDoorEnable && inputs.All(input => input.Func != DiFuncType.Door))
        {
            return false;
        }

        if (_hardware.IsGratingEnable && inputs.All(input => input.Func != DiFuncType.Grating))
        {
            return false;
        }

        return true;
    }

    private bool TryReadPosition(AxisRuntime axis, out double position, out OperationResult failure)
    {
        var result = _driver.GetPositionUnit(_hardware.CardNo, (ushort)axis.Config.Channel, out position);
        if (result == 0)
        {
            failure = OperationResult.Ok();
            return true;
        }

        failure = FailAxis(axis, "读取位置失败。");
        return false;
    }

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

    private bool TryAxis(string axisName, out AxisRuntime axis, out OperationResult failure)
    {
        if (_axes.TryGetValue(axisName, out axis!))
        {
            failure = OperationResult.Ok();
            return true;
        }

        axis = null!;
        failure = OperationResult.Fail($"轴不存在：{axisName}");
        return false;
    }

    private OperationResult FailConnect(string message)
    {
        _lastError = message;
        SetState(MotionConnectionState.Failed);
        return OperationResult.Fail(message);
    }

    private static OperationResult FailAxis(AxisRuntime axis, string message)
    {
        axis.Error = message;
        return OperationResult.Fail(message);
    }

    private void StopQuiet(AxisRuntime axis) =>
        _driver.Stop(_hardware.CardNo, (ushort)axis.Config.Channel, 0);

    private void CloseBoard()
    {
        try
        {
            _driver.EmergencyStop(_hardware.CardNo);
        }
        catch (Exception)
        {
        }

        try
        {
            _driver.BoardClose(_hardware.CardNo);
        }
        catch (Exception)
        {
        }

        ClearHomes();
        _heartbeatFailures = 0;
    }

    private void ClearHomes()
    {
        foreach (var axis in _axes.Values)
        {
            axis.Homed = false;
        }
    }

    private void SetState(MotionConnectionState state)
    {
        if (_state == state)
        {
            return;
        }

        _state = state;
        ConnectionStateChanged?.Invoke(state);
    }

    private async Task<OperationResult> RunAsync(Func<OperationResult> body, CancellationToken cancellationToken)
    {
        try
        {
            return await _queue.InvokeAsync(() => Task.FromResult(body()), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail("已取消。");
        }
    }

    private async Task<OperationResult> RunAsync(Func<Task<OperationResult>> body, CancellationToken cancellationToken)
    {
        try
        {
            return await _queue.InvokeAsync(body, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail("已取消。");
        }
    }

    private sealed class AxisRuntime(HardwareAxis config)
    {
        public HardwareAxis Config { get; } = config;

        public bool Homed { get; set; }

        public string? Error { get; set; }

        public void ResetRuntime()
        {
            Homed = false;
            Error = null;
        }
    }
}
