using System.Globalization;
using System.Text.Json.Nodes;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Modules.Motion;

/// <summary>
/// BAC / SMC 走 LTSMC，EMC 走 LTDMC。只串行化单次驱动调用，等待循环不持锁。
/// 回零超时 120 秒，气缸传感器等待 5 秒。IO 低电平有效，再叠加 ValueNegation。
/// </summary>
public sealed class LeadshineMotionAdapter : IMotionAdapter
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan StopSettleTimeout = TimeSpan.FromSeconds(5);
    private static readonly MotionConfigProjection EmptyConfig = new();
    private const double PositionEpsilon = 1e-6;
    private const ushort HomeDone = 1;
    private const uint AlarmBit = 0x01;
    private const uint PositiveLimitBit = 0x02;
    private const uint NegativeLimitBit = 0x04;
    private const uint OriginBit = 0x10;
    private static readonly TimeSpan ResetTimeout = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan ResetSettleDelay = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan HomeSettleDelay = TimeSpan.FromMilliseconds(1000);
    private const ushort EtherCatPort = 2;
    private const ushort NodeOdLength = 32;

    private readonly HardwareConfig _hardware;
    private readonly SynchronizedLeadshineCard _card;
    private readonly TimeProvider _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Dictionary<string, AxisRuntime> _axes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cylinderErrors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _stopRequests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _absOffsets = new(StringComparer.Ordinal);

    private int _state = (int)MotionConnectionState.Disconnected;
    private string? _lastError;
    private int _heartbeatFailures;
    private int _emergencyStopEpoch;
    private int _linkCheckEnabled = 1;
    private CancellationTokenSource? _resetCts;
    private CancellationTokenSource? _connectCts;

    internal LeadshineMotionAdapter(
        HardwareConfig hardware,
        ILeadshineDriver driver,
        TimeProvider clock,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        _hardware = hardware;
        _card = new SynchronizedLeadshineCard(driver);
        _clock = clock;
        _delay = delay;
        foreach (var axis in hardware.Axes)
        {
            _axes[axis.Name] = new AxisRuntime(axis);
            _stopRequests[axis.Name] = 0;
        }
    }

    internal int MaxConcurrentDriverCalls => _card.MaxConcurrent;

    internal int AxisStopRequests(string axisName) => ReadAxisStop(axisName);

    internal HardwareConfig Hardware => _hardware;

    public MotionConnectionState ConnectionState => (MotionConnectionState)Volatile.Read(ref _state);

    public string? LastError => Volatile.Read(ref _lastError);

    public string? SafetyConfigWarning => InputsComplete() ? null : "安全输入缺失";

    public MotionConfigProjection Config =>
        ConnectionState == MotionConnectionState.Connected ? _hardware.ToProjection() : EmptyConfig;

    public MotionConfigProjection LoadedConfig => _hardware.ToProjection();

    public bool AutoOpen => _hardware.AutoOpen;

    public event Action<MotionConnectionState>? ConnectionStateChanged;

    public Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = Interlocked.CompareExchange(ref _connectCts, linked, null);
        if (previous is not null)
        {
            linked.Dispose();
            return Task.FromResult(OperationResult.Fail("板卡正在连接。"));
        }

        return ConnectAndClearAsync(linked);
    }

    public void CancelConnect()
    {
        try
        {
            Volatile.Read(ref _connectCts)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
        RunAsync(() => DisconnectCore(), cancellationToken);

    public Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var previous = Interlocked.CompareExchange(ref _resetCts, linked, null);
        if (previous is not null)
        {
            linked.Dispose();
            return Task.FromResult(OperationResult.Fail("板卡正在复位。"));
        }

        return ResetAndClearAsync(linked);
    }

    public void CancelReset()
    {
        try
        {
            Volatile.Read(ref _resetCts)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task<OperationResult> ConnectAndClearAsync(CancellationTokenSource linked)
    {
        try
        {
            return await RunAsync(() => ConnectCore(linked.Token), linked.Token).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.CompareExchange(ref _connectCts, null, linked);
            linked.Dispose();
        }
    }

    private async Task<OperationResult> ResetAndClearAsync(CancellationTokenSource linked)
    {
        try
        {
            return await RunAsync(() => ResetCore(linked.Token), linked.Token).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.CompareExchange(ref _resetCts, null, linked);
            linked.Dispose();
        }
    }

    public void PulseHeartbeat() => PulseCore();

    public AxisStatus? GetAxisStatus(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return ReadAxisStatusCore(axisName);
    }

    public IReadOnlyList<AxisStatus> ReadAxisStatuses() => ReadAxisStatusesCore();

    public string? GetAxisError(string axisName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return _axes.TryGetValue(axisName, out var axis) ? axis.Error : null;
    }

    public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => Task.FromResult(ClearAlarmCore(axisName)), cancellationToken);
    }

    public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => Task.FromResult(EnableCore(axisName)), cancellationToken);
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
        return ConnectionState == MotionConnectionState.Connected
            && _axes.TryGetValue(axisName, out var axis)
            && axis.Homed;
    }

    public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => Task.FromResult(ClearPositionCore(axisName)), cancellationToken);
    }

    public Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => Task.FromResult(SetZeroCore(axisName, persistAxisJson)), cancellationToken);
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
        return RunAsync(() => Task.FromResult(JogCore(axisName, direction, velocity)), cancellationToken);
    }

    public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        RequestAxisStop(axisName);
        return RunAsync(() => StopAxisCore(axisName), CancellationToken.None);
    }

    public Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var axis in _hardware.Axes)
        {
            RequestAxisStop(axis.Name);
        }

        return RunAsync(StopAllCore, CancellationToken.None);
    }

    public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _emergencyStopEpoch);
        return RunAsync(() => Task.FromResult(EmergencyStopCore()), cancellationToken);
    }

    public CylinderStatus? GetCylinderStatus(string cylinderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return ReadCylinderCore(cylinderName);
    }

    public IReadOnlyList<CylinderStatus> ReadCylinderStatuses() => ReadCylindersCore();

    public string? GetCylinderError(string cylinderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cylinderName);
        return _cylinderErrors.TryGetValue(cylinderName, out var error) ? error : null;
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
        RunAsync(() => Task.FromResult(CylindersOffCore()), cancellationToken);

    public Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(axisName);
        return RunAsync(() => SearchLimitCore(axisName, safetyDistance, maxTravel, cancellationToken), cancellationToken);
    }

    public SafetySample ReadSafetySample() => ReadSafetyCore();

    public bool? ReadDi(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ReadDiCore(name);
    }

    public bool? ReadDo(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ReadDoCore(name);
    }

    public IReadOnlyList<IoSample> ReadDigitalInputs() => ReadInputsCore();

    public IReadOnlyList<IoSample> ReadDigitalOutputs() => ReadOutputsCore();

    public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return RunAsync(() => Task.FromResult(WriteDoCore(name, value)), cancellationToken);
    }

    private OperationResult ConnectCore() => ConnectCore(CancellationToken.None);

    private OperationResult ConnectCore(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ConnectionState == MotionConnectionState.Connected)
        {
            return OperationResult.Ok();
        }

        SetState(MotionConnectionState.Connecting);
        var init = _card.Call(driver => driver.BoardInit(_hardware.CardNo, _hardware.Ip, _hardware.Baud));
        if (init != 0)
        {
            return FailConnect($"打开板卡失败，错误码 {init}。");
        }

        if (_hardware.CardKind == LeadshineCardKind.Dmc && !string.IsNullOrWhiteSpace(_hardware.EmcConfigPath))
        {
            var download = _card.Call(driver => driver.DownloadConfigFile(_hardware.CardNo, _hardware.EmcConfigPath));
            if (download != 0)
            {
                download = _card.Call(driver => driver.DownloadConfigFile(_hardware.CardNo, _hardware.EmcConfigPath));
            }

            if (download != 0)
            {
                CloseBoard();
                return FailConnect($"下载 {HardwareDefaults.EmcConfigFileName} 失败，错误码 {download}。");
            }
        }

        foreach (var axis in _hardware.Axes)
        {
            _card.Call(driver => driver.SetEquiv(_hardware.CardNo, (ushort)axis.Channel, axis.Equiv));
            if (axis.IsAbsEncoder)
            {
                var offset = _absOffsets.TryGetValue(axis.Name, out var stored) ? stored : axis.OffsetPos;
                var applied = _card.Call(driver => driver.SetOffsetPos(_hardware.CardNo, (ushort)axis.Channel, offset));
                if (applied != 0)
                {
                    CloseBoard();
                    return FailConnect($"设置轴 {axis.Name} 绝对值偏移失败，错误码 {applied}。");
                }
            }
        }

        _card.Call(driver => driver.EnableAxis(_hardware.CardNo, 255));
        Volatile.Write(ref _linkCheckEnabled, ProbeVersion() ? 1 : 0);

        var shields = WriteShieldOutputs();
        if (!shields.Success)
        {
            CloseBoard();
            return FailConnect(shields.Message);
        }

        foreach (var axis in _axes.Values)
        {
            axis.ResetRuntime();
        }

        Volatile.Write(ref _heartbeatFailures, 0);
        Volatile.Write(ref _lastError, null);
        SetState(MotionConnectionState.Connected);
        return OperationResult.Ok();
    }

    private OperationResult DisconnectCore()
    {
        if (ConnectionState == MotionConnectionState.Disconnected)
        {
            return OperationResult.Ok();
        }

        CloseBoard();
        Volatile.Write(ref _lastError, null);
        SetState(MotionConnectionState.Disconnected);
        return OperationResult.Ok();
    }

    private async Task<OperationResult> ResetCore(CancellationToken cancellationToken)
    {
        if (ConnectionState != MotionConnectionState.Connected)
        {
            return OperationResult.Fail("未连接，不能复位。");
        }

        SetState(MotionConnectionState.Resetting);
        ClearHomes();
        var completed = false;
        try
        {
            var reset = _card.Call(driver => driver.SoftReset(_hardware.CardNo));
            _card.Call(driver => driver.ClearBusError(_hardware.CardNo, EtherCatPort));
            if (reset != 0)
            {
                Volatile.Write(ref _lastError, $"复位板卡失败，错误码 {reset}。");
                return OperationResult.Fail(LastError!);
            }

            var deadline = _clock.GetUtcNow() + ResetTimeout;
            var cleared = false;
            var reconnected = false;
            while (_clock.GetUtcNow() < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = _card.Call(driver =>
                {
                    var result = driver.GetBusError(_hardware.CardNo, EtherCatPort, out var value);
                    return (result, value);
                });
                if (read.result == 0 && read.value == 0)
                {
                    cleared = true;
                    break;
                }

                if (read.result != 0 && !reconnected && (read.result == 9 || !ReadCardVersionOk()))
                {
                    DisconnectCore();
                    await _delay(ResetSettleDelay, cancellationToken).ConfigureAwait(false);
                    var reconnect = ConnectWithRetry();
                    if (!reconnect.Success)
                    {
                        return reconnect;
                    }

                    reconnected = true;
                    SetState(MotionConnectionState.Resetting);
                    continue;
                }

                await _delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }

            if (!cleared)
            {
                Volatile.Write(ref _lastError, "复位后总线错误未清除。");
                return OperationResult.Fail(LastError!);
            }

            await _delay(ResetSettleDelay, cancellationToken).ConfigureAwait(false);
            DisconnectCore();
            var restored = ConnectWithRetry();
            if (!restored.Success)
            {
                return restored;
            }

            completed = true;
            return OperationResult.Ok();
        }
        finally
        {
            if (!completed)
            {
                CloseBoard();
                if (ConnectionState != MotionConnectionState.Failed)
                {
                    SetState(MotionConnectionState.Failed);
                }
            }
        }
    }

    private OperationResult ConnectWithRetry()
    {
        OperationResult last = OperationResult.Fail("重新连接失败。");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            last = ConnectCore();
            if (last.Success)
            {
                return last;
            }
        }

        return last;
    }

    private bool ReadCardVersionOk()
    {
        uint version = 0;
        return _card.Call(driver => driver.GetCardVersion(_hardware.CardNo, out version) == 0);
    }

    private void PulseCore()
    {
        if (ConnectionState != MotionConnectionState.Connected || Volatile.Read(ref _linkCheckEnabled) == 0)
        {
            return;
        }

        uint version = 0;
        var ok = _card.Call(driver => driver.GetCardVersion(_hardware.CardNo, out version) == 0);
        if (ok)
        {
            Volatile.Write(ref _heartbeatFailures, 0);
            return;
        }

        var failures = Interlocked.Increment(ref _heartbeatFailures);
        if (failures < MotionLimits.LinkFailLimit)
        {
            return;
        }

        CloseBoard();
        Volatile.Write(ref _lastError, $"通讯连续失败 {MotionLimits.LinkFailLimit} 次，板卡已关闭。");
        SetState(MotionConnectionState.Failed);
    }

    private bool ProbeVersion()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            uint version = 0;
            if (_card.Call(driver => driver.GetCardVersion(_hardware.CardNo, out version) == 0))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<OperationResult> HomeAxisCore(string axisName, CancellationToken cancellationToken)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        var estop = Volatile.Read(ref _emergencyStopEpoch);
        var axisStop = ReadAxisStop(axis.Config.Name);
        axis.Homed = false;
        axis.Error = null;
        try
        {
            if (axis.Config.IsAbsEncoder || axis.Config.HomeKind == AxisHomeKind.AbsoluteEncoder)
            {
                if (!TryHomeSpeeds(axis, out _, out var absSpeed, out var absVel, out var speedFailure))
                {
                    axis.Error = speedFailure.Message;
                    return speedFailure;
                }

                var moved = await MoveToCore(axis.Config.Name, 0, absVel, true, cancellationToken, absSpeed)
                    .ConfigureAwait(false);
                if (!moved.Success)
                {
                    axis.Homed = false;
                    axis.Error = moved.Message;
                    return moved;
                }

                if (StopRequested(axis.Config.Name, estop, axisStop) || HasAlarm(axis))
                {
                    axis.Homed = false;
                    axis.Error = HasAlarm(axis) ? $"轴 {axis.Config.Name} 回零报警。" : "回零被停止。";
                    return OperationResult.Fail(axis.Error);
                }

                axis.Homed = true;
                return OperationResult.Ok();
            }

            if (!CanContinue(axis, estop, axisStop, cancellationToken, out var blockedHome))
            {
                axis.Error = blockedHome.Message;
                return blockedHome;
            }

            var started = StartHome(axis);
            if (!started.Success)
            {
                axis.Error = started.Message;
                return started;
            }

            var waited = await WaitHomeAsync(axis, estop, axisStop, cancellationToken).ConfigureAwait(false);
            if (!waited.Success)
            {
                await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
                axis.Homed = false;
                axis.Error = waited.Message;
                return waited;
            }

            if (axis.Config.HomeKind == AxisHomeKind.EtherCatServo
                && axis.Config.MotorType != 1
                && axis.Config.HomeOffset != 0)
            {
                if (!TryHomeSpeeds(axis, out var rawSpeed, out _, out var homeVel, out var offsetFailure))
                {
                    axis.Error = offsetFailure.Message;
                    return offsetFailure;
                }

                var offsetMove = await MoveRelativeCore(
                    axis.Config.Name,
                    axis.Config.HomeOffset,
                    homeVel,
                    true,
                    cancellationToken,
                    rawSpeed,
                    estop,
                    axisStop).ConfigureAwait(false);
                if (!offsetMove.Success)
                {
                    axis.Homed = false;
                    axis.Error = offsetMove.Message;
                    return offsetMove;
                }
            }

            if (axis.Config.HomeKind == AxisHomeKind.EtherCatServo)
            {
                await _delay(HomeSettleDelay, cancellationToken).ConfigureAwait(false);
                var channel = (ushort)axis.Config.Channel;
                _card.Call(driver => driver.SetPositionUnit(_hardware.CardNo, channel, axis.Config.HomeCoordinate));
                _card.Call(driver => driver.SetEncoderUnit(_hardware.CardNo, channel, axis.Config.HomeCoordinate));
                _card.Call(driver => driver.ClearAxisError(_hardware.CardNo, channel));
            }

            if (StopRequested(axis.Config.Name, estop, axisStop) || HasAlarm(axis))
            {
                axis.Homed = false;
                axis.Error = HasAlarm(axis) ? $"轴 {axis.Config.Name} 回零报警。" : "回零被停止。";
                return OperationResult.Fail(axis.Error);
            }

            axis.Homed = true;
            axis.Error = null;
            return OperationResult.Ok();
        }
        catch (OperationCanceledException)
        {
            await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
            axis.Homed = false;
            axis.Error = "回零已取消。";
            return OperationResult.Fail(axis.Error);
        }
    }

    private OperationResult StartHome(AxisRuntime axis)
    {
        var channel = (ushort)axis.Config.Channel;
        var etherCat = axis.Config.HomeKind == AxisHomeKind.EtherCatServo;
        var mapped = etherCat
            ? LeadshineHomeMode.ForEtherCat(axis.Config.HomeMode, axis.Config.HomeDirection, axis.Config.MotorType)
            : LeadshineHomeMode.ForPulse(axis.Config.HomeMode);
        if (mapped < 0)
        {
            return OperationResult.Fail($"轴 {axis.Config.Name} 的回零模式不受支持。");
        }

        if (!TryHomeSpeeds(axis, out _, out var speed, out _, out var speedFailure))
        {
            return speedFailure;
        }

        var offset = !etherCat || axis.Config.MotorType == 1 ? axis.Config.HomeOffset : 0;
        if (_hardware.CardKind == LeadshineCardKind.Smc)
        {
            var dir = etherCat ? (ushort)0 : LeadshineHomeMode.Direction(axis.Config.HomeDirection);
            var mode = _card.Call(driver => driver.SetHomeMode(_hardware.CardNo, channel, dir, 1.0, (ushort)mapped, 0));
            var position = _card.Call(driver => driver.SetHomePositionUnit(_hardware.CardNo, channel, 2, offset));
            var profile = _card.Call(driver => driver.SetHomeProfileUnit(
                _hardware.CardNo, channel, speed.StartVel, speed.MoveVel, speed.Acc, speed.Dec));
            if (mode != 0 || position != 0 || profile != 0)
            {
                return OperationResult.Fail($"轴 {axis.Config.Name} 设置回零参数失败。");
            }

            return _card.Call(driver => driver.HomeMove(_hardware.CardNo, channel)) == 0
                ? OperationResult.Ok()
                : OperationResult.Fail($"轴 {axis.Config.Name} 启动回零失败。");
        }

        var bus = _card.Call(driver => driver.SetBusHomeProfile(
            _hardware.CardNo, channel, (ushort)mapped, speed.StartVel, speed.MoveVel, speed.Acc, speed.Dec, offset));
        if (bus != 0)
        {
            return OperationResult.Fail($"轴 {axis.Config.Name} 设置回零参数失败。");
        }

        return _card.Call(driver => driver.BusHomeMove(_hardware.CardNo, channel, etherCat)) == 0
            ? OperationResult.Ok()
            : OperationResult.Fail($"轴 {axis.Config.Name} 启动回零失败。");
    }

    private async Task<OperationResult> WaitHomeAsync(
        AxisRuntime axis,
        int estop,
        int axisStop,
        CancellationToken cancellationToken)
    {
        var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(MotionLimits.HomeTimeoutSeconds);
        var readFailures = 0;
        while (_clock.GetUtcNow() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (StopRequested(axis.Config.Name, estop, axisStop))
            {
                await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
                return OperationResult.Fail($"轴 {axis.Config.Name} 回零被停止。");
            }

            if (HasAlarm(axis))
            {
                StopQuiet(axis, immediate: true);
                return OperationResult.Fail($"轴 {axis.Config.Name} 回零报警。");
            }

            var result = _card.Call(driver =>
            {
                var code = driver.GetHomeResult(_hardware.CardNo, (ushort)axis.Config.Channel, out var value);
                return (code, value);
            });
            if (result.code != 0)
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
                if (result.value == HomeDone)
                {
                    return OperationResult.Ok();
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
        var speed = _hardware.FindSpeed(speedName);
        if (speed is null)
        {
            return OperationResult.Fail($"速度档不存在：{speedName}");
        }

        if (speed.MoveVel <= 0)
        {
            return OperationResult.Fail($"速度档 {speedName} 的 MoveVel 必须大于 0。");
        }

        return await MoveToCore(axisName, position, speed.MoveVel, waitForInPosition, cancellationToken, speed)
            .ConfigureAwait(false);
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

        return await MoveRelativeCore(axisName, distance, velocity, waitForInPosition, cancellationToken, profile: null)
            .ConfigureAwait(false);
    }

    private async Task<OperationResult> MoveRelativeCore(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken,
        HardwareSpeed? profile,
        int? capturedEstop = null,
        int? capturedAxisStop = null)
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

        return await MoveToCore(
                axisName,
                current + distance,
                velocity,
                waitForInPosition,
                cancellationToken,
                profile,
                capturedEstop,
                capturedAxisStop)
            .ConfigureAwait(false);
    }

    private Task<OperationResult> MoveToCore(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken) =>
        MoveToCore(axisName, position, velocity, waitForInPosition, cancellationToken, profile: null);

    private async Task<OperationResult> MoveToCore(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken,
        HardwareSpeed? profile,
        int? capturedEstop = null,
        int? capturedAxisStop = null)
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

        if (axis.Config.MaxVel > 0 && velocity > axis.Config.MaxVel)
        {
            velocity = axis.Config.MaxVel;
        }

        var speed = profile ?? new HardwareSpeed
        {
            Name = "",
            MoveVel = velocity,
            MaxVel = velocity,
            StartVel = Math.Min(velocity, 1),
            StopVel = 0,
            Acc = 0.1,
            Dec = 0.1,
        };
        if (speed.MaxVel > 0 && velocity > speed.MaxVel)
        {
            velocity = speed.MaxVel;
        }

        var channel = (ushort)axis.Config.Channel;
        var estop = capturedEstop ?? Volatile.Read(ref _emergencyStopEpoch);
        var axisStop = capturedAxisStop ?? ReadAxisStop(axis.Config.Name);
        if (!CanContinue(axis, estop, axisStop, cancellationToken, out var blocked))
        {
            return blocked;
        }

        if (axis.Config.IsHasEncoder && !EncoderMatches(axis, "运动前", out var encoderFailure))
        {
            return encoderFailure;
        }

        var setup = ApplyProfile(channel, speed, velocity);
        if (!setup.Success)
        {
            return FailAxis(axis, setup.Message);
        }

        if (!CanContinue(axis, estop, axisStop, cancellationToken, out blocked))
        {
            return blocked;
        }

        var move = _card.Call(driver => driver.PmoveUnit(_hardware.CardNo, channel, position, 1));
        if (move != 0)
        {
            return FailAxis(axis, $"下发运动失败，错误码 {move}。");
        }

        if (!waitForInPosition)
        {
            return OperationResult.Ok();
        }

        var waited = await WaitDoneAsync(axis, MotionLimits.MoveTimeoutSeconds, estop, axisStop, cancellationToken)
            .ConfigureAwait(false);
        if (!waited.Success)
        {
            return waited;
        }

        return await VerifyArrivalAsync(axis, position, estop, axisStop, cancellationToken).ConfigureAwait(false);
    }

    private OperationResult ApplyProfile(ushort channel, HardwareSpeed speed, double velocity)
    {
        var s = _card.Call(driver => driver.SetSProfile(_hardware.CardNo, channel, 0, 0));
        var profile = _card.Call(driver => driver.SetProfileUnit(
            _hardware.CardNo,
            channel,
            speed.StartVel,
            velocity,
            speed.Acc,
            speed.Dec,
            speed.StopVel));
        var dec = _card.Call(driver => driver.SetDecStopTime(_hardware.CardNo, channel, speed.Dec));
        // 原版在 Dec == 0 时仍下发减速停止时间，但不把该步返回值当作失败（SMC / DMC 相同）。
        var decOk = speed.Dec > 0 ? dec == 0 : true;
        return s == 0 && profile == 0 && decOk
            ? OperationResult.Ok()
            : OperationResult.Fail("设置速度曲线失败。");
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

        if (axis.Config.MaxVel > 0 && velocity > axis.Config.MaxVel)
        {
            velocity = axis.Config.MaxVel;
        }

        var channel = (ushort)axis.Config.Channel;
        var setup = ApplyProfile(channel, new HardwareSpeed
        {
            Name = "",
            MoveVel = velocity,
            StartVel = Math.Min(velocity, 1),
            Acc = 0.1,
            Dec = 0.1,
        }, velocity);
        if (!setup.Success)
        {
            return FailAxis(axis, setup.Message);
        }

        var dir = direction == JogDirection.Positive ? (ushort)1 : (ushort)0;
        return _card.Call(driver => driver.Vmove(_hardware.CardNo, channel, dir)) == 0
            ? OperationResult.Ok()
            : FailAxis(axis, "点动失败。");
    }

    private async Task<OperationResult> StopAxisCore(string axisName)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        await StopAndWaitAsync(axis, Volatile.Read(ref _emergencyStopEpoch), immediate: false)
            .ConfigureAwait(false);
        return OperationResult.Ok();
    }

    private async Task<OperationResult> StopAllCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        string? unconfirmed = null;
        var rejected = false;
        var issued = new List<AxisRuntime>();
        foreach (var axisConfig in _hardware.Axes)
        {
            if (!TryAxis(axisConfig.Name, out var axis, out _))
            {
                if (unconfirmed is null)
                {
                    unconfirmed = axisConfig.Name;
                    rejected = true;
                }

                continue;
            }

            try
            {
                if (_card.Call(driver => driver.Stop(_hardware.CardNo, (ushort)axis.Config.Channel, 0)) != 0)
                {
                    if (unconfirmed is null)
                    {
                        unconfirmed = axis.Config.Name;
                        rejected = true;
                    }

                    continue;
                }

                issued.Add(axis);
            }
            catch (Exception)
            {
                if (unconfirmed is null)
                {
                    unconfirmed = axis.Config.Name;
                    rejected = true;
                }
            }
        }

        if (rejected && unconfirmed is not null)
        {
            throw new AxisStopUnconfirmedException(unconfirmed, $"轴 {unconfirmed} 减速停被拒绝。");
        }

        var estop = Volatile.Read(ref _emergencyStopEpoch);
        unconfirmed = await WaitIssuedAxesAsync(issued, estop).ConfigureAwait(false);

        if (unconfirmed is not null)
        {
            throw new AxisStopUnconfirmedException(
                unconfirmed,
                $"轴 {unconfirmed} 减速停已接受，但无法确认停稳。");
        }

        return OperationResult.Ok();
    }

    private OperationResult EmergencyStopCore()
    {
        if (!RequireConnected(out var failure))
        {
            return failure;
        }

        return _card.Call(driver => driver.EmergencyStop(_hardware.CardNo)) == 0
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
        return _card.Call(driver => driver.ClearAxisError(_hardware.CardNo, (ushort)axis.Config.Channel)) == 0
            ? OperationResult.Ok()
            : FailAxis(axis, "清除轴报警失败。");
    }

    private OperationResult EnableCore(string axisName)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        axis.Error = null;
        _card.Call(driver => driver.ClearAxisError(_hardware.CardNo, (ushort)axis.Config.Channel));
        return _card.Call(driver => driver.EnableAxis(_hardware.CardNo, (ushort)axis.Config.Channel)) == 0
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
        var pos = _card.Call(driver => driver.SetPositionUnit(_hardware.CardNo, channel, 0));
        var enc = _card.Call(driver => driver.SetEncoderUnit(_hardware.CardNo, channel, 0));
        return pos == 0 && enc == 0 ? OperationResult.Ok() : FailAxis(axis, "清除位置失败。");
    }

    private OperationResult SetZeroCore(string axisName, bool persistAxisJson)
    {
        if (!RequireConnected(out var failure) || !TryAxis(axisName, out var axis, out failure))
        {
            return failure;
        }

        if (!axis.Config.IsAbsEncoder && axis.Config.HomeKind != AxisHomeKind.AbsoluteEncoder)
        {
            return OperationResult.Fail("只有绝对值编码器轴可以设零点。");
        }

        if (!axis.Config.HasSlaveId)
        {
            return OperationResult.Fail($"轴 {axisName} 未配置 SlaveId。");
        }

        var read = _card.Call(driver =>
        {
            var code = driver.GetNodeOd(
                _hardware.CardNo,
                EtherCatPort,
                (ushort)axis.Config.SlaveId,
                (ushort)axis.Config.Address,
                (ushort)axis.Config.SubIndex,
                NodeOdLength,
                out var value);
            return (code, value);
        });
        if (read.code != 0)
        {
            return FailAxis(axis, $"读取轴 {axisName} 绝对值编码器失败。");
        }

        var applied = _card.Call(driver => driver.SetOffsetPos(_hardware.CardNo, (ushort)axis.Config.Channel, read.value));
        if (applied != 0)
        {
            return FailAxis(axis, $"设置轴 {axisName} 绝对值偏移失败。");
        }

        _absOffsets[axisName] = read.value;
        axis.Homed = false;
        if (persistAxisJson)
        {
            var persisted = PersistAxisFile(axis.Config.Name, read.value);
            if (!persisted.Success)
            {
                return persisted;
            }
        }

        return OperationResult.Ok();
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

        var estop = Volatile.Read(ref _emergencyStopEpoch);
        var axisStop = ReadAxisStop(axisName);
        if (!CanContinue(axis, estop, axisStop, cancellationToken, out failure))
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
        try
        {
            while (_clock.GetUtcNow() < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (StopRequested(axisName, estop, axisStop))
                {
                    await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
                    return OperationResult.Fail($"轴 {axisName} 寻限位被停止。");
                }

                var io = _card.Call(driver => driver.AxisIoStatus(_hardware.CardNo, (ushort)axis.Config.Channel));
                if ((io & AlarmBit) != 0)
                {
                    StopQuiet(axis, immediate: true);
                    return OperationResult.Fail($"轴 {axisName} 寻限位报警。");
                }

                if ((io & PositiveLimitBit) != 0)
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
        }
        catch (OperationCanceledException)
        {
            await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
            throw;
        }

        await StopAndWaitAsync(axis, estop, immediate: hit).ConfigureAwait(false);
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

    private async Task<OperationResult> WaitDoneAsync(
        AxisRuntime axis,
        int timeoutSeconds,
        int estop,
        int axisStop,
        CancellationToken cancellationToken,
        bool checkStop = true,
        bool checkAlarm = true)
    {
        var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(timeoutSeconds);
        var readFailures = 0;
        try
        {
            while (_clock.GetUtcNow() < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (checkStop && StopRequested(axis.Config.Name, estop, axisStop))
                {
                    await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
                    return FailAxis(axis, "运动被停止。");
                }

                if (checkAlarm && HasAlarm(axis))
                {
                    StopQuiet(axis, immediate: true);
                    return FailAxis(axis, $"轴 {axis.Config.Name} 运动报警。");
                }

                var done = _card.Call(driver => driver.CheckDone(_hardware.CardNo, (ushort)axis.Config.Channel));
                if (done < 0)
                {
                    readFailures++;
                    if (readFailures >= MotionLimits.StatusReadFailureLimit)
                    {
                        StopQuiet(axis, immediate: false);
                        return FailAxis(axis, "到位状态连续读取失败。");
                    }
                }
                else
                {
                    readFailures = 0;
                    if (done == 1)
                    {
                        if (checkStop && StopRequested(axis.Config.Name, estop, axisStop))
                        {
                            return FailAxis(axis, "运动被停止。");
                        }

                        if (checkAlarm)
                        {
                            var io = ReadIo(axis);
                            if ((io & (AlarmBit | PositiveLimitBit | NegativeLimitBit)) != 0)
                            {
                                return FailAxis(
                                    axis,
                                    (io & AlarmBit) != 0
                                        ? $"轴 {axis.Config.Name} 运动结束时处于伺服报警状态。"
                                        : $"轴 {axis.Config.Name} 运动结束时处于限位触发状态。");
                            }
                        }

                        axis.Error = null;
                        return OperationResult.Ok();
                    }
                }

                await _delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            if (checkStop)
            {
                await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
            }

            throw;
        }

        await StopAndWaitAsync(axis, estop, immediate: false).ConfigureAwait(false);
        return FailAxis(axis, "运动超时。");
    }

    private async Task<OperationResult> VerifyArrivalAsync(
        AxisRuntime axis,
        double target,
        int estop,
        int axisStop,
        CancellationToken cancellationToken)
    {
        if (!axis.Config.IsHasEncoder)
        {
            return OperationResult.Ok();
        }

        var settleMs = Math.Max(0, axis.Config.EncoderAndPositionStableDelayMs);
        if (settleMs > 0)
        {
            await _delay(TimeSpan.FromMilliseconds(settleMs), cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (StopRequested(axis.Config.Name, estop, axisStop))
        {
            return FailAxis(axis, "运动被停止。");
        }

        if (!EncoderMatches(axis, "到位后", out var encoderFailure))
        {
            return encoderFailure;
        }

        if (!TryReadPosition(axis, out var actual, out var failure))
        {
            return failure;
        }

        if (StopRequested(axis.Config.Name, estop, axisStop))
        {
            return FailAxis(axis, "运动被停止。");
        }

        var gap = axis.Config.TargetAndActPositionGap;
        if (Math.Abs(actual - target) <= gap + PositionEpsilon)
        {
            axis.Error = null;
            return OperationResult.Ok();
        }

        return FailAxis(
            axis,
            $"轴 {axis.Config.Name} 到位校验失败：目标 {target:F3}，实际 {actual:F3}，允许偏差 {gap}。");
    }

    private bool EncoderMatches(AxisRuntime axis, string stage, out OperationResult failure)
    {
        if (!TryReadPosition(axis, out var command, out failure)
            || !TryReadEncoder(axis, out var encoder, out failure))
        {
            return false;
        }

        var gap = axis.Config.EncoderAndPositionGap;
        if (Math.Abs(command - encoder) <= gap + PositionEpsilon)
        {
            failure = OperationResult.Ok();
            return true;
        }

        failure = FailAxis(
            axis,
            $"轴 {axis.Config.Name} {stage}编码器校验失败：指令位置 {command:F3}，编码器 {encoder:F3}，允许偏差 {gap}。");
        return false;
    }

    private bool CanContinue(
        AxisRuntime axis,
        int estop,
        int axisStop,
        CancellationToken cancellationToken,
        out OperationResult failure)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ConnectionState != MotionConnectionState.Connected)
        {
            failure = FailAxis(axis, "运动期间板卡已断开或正在复位。");
            return false;
        }

        if (StopRequested(axis.Config.Name, estop, axisStop))
        {
            failure = FailAxis(axis, "运动在下发前已被停止。");
            return false;
        }

        failure = OperationResult.Ok();
        return true;
    }

    private bool StopAborted(int estop) =>
        ConnectionState != MotionConnectionState.Connected
        || Volatile.Read(ref _emergencyStopEpoch) != estop;

    private async Task StopAndWaitAsync(
        AxisRuntime axis,
        int estop,
        bool immediate,
        bool issueStop = true)
    {
        if (StopAborted(estop))
        {
            return;
        }

        try
        {
            if (issueStop
                && _card.Call(driver => driver.Stop(
                    _hardware.CardNo,
                    (ushort)axis.Config.Channel,
                    immediate ? (ushort)1 : (ushort)0)) != 0)
            {
                throw new InvalidOperationException(immediate ? "立即停止指令失败。" : "减速停止指令失败。");
            }

            var deadline = _clock.GetUtcNow() + StopSettleTimeout;
            while (_clock.GetUtcNow() < deadline)
            {
                if (StopAborted(estop))
                {
                    return;
                }

                var done = _card.Call(driver => driver.CheckDone(_hardware.CardNo, (ushort)axis.Config.Channel));
                if (done == 1)
                {
                    return;
                }

                await _delay(PollInterval, CancellationToken.None).ConfigureAwait(false);
            }

            throw new TimeoutException($"等待 {StopSettleTimeout.TotalSeconds:0} 秒后轴仍未停止。");
        }
        catch (Exception ex) when (ex is not AxisStopUnconfirmedException)
        {
            if (StopAborted(estop))
            {
                return;
            }

            var message = $"轴 {axis.Config.Name} 未确认停稳：{ex.Message}";
            axis.Error = message;
            throw new AxisStopUnconfirmedException(axis.Config.Name, message, ex);
        }
    }

    private async Task<string?> WaitIssuedAxesAsync(List<AxisRuntime> issued, int estop)
    {
        try
        {
            var deadline = _clock.GetUtcNow() + StopSettleTimeout;
            while (_clock.GetUtcNow() < deadline)
            {
                if (StopAborted(estop))
                {
                    return null;
                }

                var pending = false;
                foreach (var axis in issued)
                {
                    var done = _card.Call(driver => driver.CheckDone(_hardware.CardNo, (ushort)axis.Config.Channel));
                    if (done != 1)
                    {
                        pending = true;
                        break;
                    }
                }

                if (!pending)
                {
                    return null;
                }

                await _delay(PollInterval, CancellationToken.None).ConfigureAwait(false);
            }

            foreach (var axis in issued)
            {
                var done = _card.Call(driver => driver.CheckDone(_hardware.CardNo, (ushort)axis.Config.Channel));
                if (done != 1)
                {
                    return axis.Config.Name;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is not AxisStopUnconfirmedException)
        {
            if (StopAborted(estop))
            {
                return null;
            }

            var axisName = issued.Count > 0 ? issued[0].Config.Name : "";
            var message = $"轴 {axisName} 未确认停稳：{ex.Message}";
            if (issued.Count > 0)
            {
                issued[0].Error = message;
            }

            throw new AxisStopUnconfirmedException(axisName, message, ex);
        }
    }

    private AxisStatus? ReadAxisStatusCore(string axisName)
    {
        if (ConnectionState != MotionConnectionState.Connected || !_axes.TryGetValue(axisName, out var axis))
        {
            return null;
        }

        var channel = (ushort)axis.Config.Channel;
        double command = 0;
        double encoder = 0;
        _card.Call(driver => driver.GetPositionUnit(_hardware.CardNo, channel, out command));
        _card.Call(driver => driver.GetEncoderUnit(_hardware.CardNo, channel, out encoder));
        _card.Call(driver =>
        {
            driver.ReadCurrentSpeedUnit(_hardware.CardNo, channel, out _);
            return 0;
        });
        var io = _card.Call(driver => driver.AxisIoStatus(_hardware.CardNo, channel));
        var done = _card.Call(driver => driver.CheckDone(_hardware.CardNo, channel));
        // 原版 CheckDone 非 1（含错误码）按运动中处理，避免调用方向状态未知的轴下发动作。
        var moving = done != 1;
        var enabled = _card.Call(driver => driver.IsServoOn(_hardware.CardNo, channel));
        return new AxisStatus
        {
            Name = axis.Config.Name,
            CommandPosition = command,
            EncoderPosition = encoder,
            Alarm = (io & AlarmBit) != 0,
            PositiveLimit = (io & PositiveLimitBit) != 0,
            NegativeLimit = (io & NegativeLimitBit) != 0,
            Origin = (io & OriginBit) != 0,
            Moving = moving,
            IsHomed = axis.Homed,
            Enabled = enabled,
            Error = axis.Error,
        };
    }

    private List<AxisStatus> ReadAxisStatusesCore()
    {
        if (ConnectionState != MotionConnectionState.Connected)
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
        if (ConnectionState != MotionConnectionState.Connected)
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
        if (ConnectionState != MotionConnectionState.Connected)
        {
            return [];
        }

        return _hardware.Cylinders
            .Select(cylinder => ReadCylinderCore(cylinder.Name))
            .Where(status => status is not null)
            .Cast<CylinderStatus>()
            .ToList();
    }

    private SafetySample ReadSafetyCore()
    {
        if (ConnectionState != MotionConnectionState.Connected)
        {
            return new SafetySample { ReadFailed = true };
        }

        try
        {
            if (!TryAggregate(DiFuncType.EStop, any: true, out var eStop)
                || !TryAggregate(DiFuncType.Stop, any: true, out var stop)
                || !TryAggregate(DiFuncType.Reset, any: true, out var reset)
                || !TryAggregate(DiFuncType.Start, any: false, out var start)
                || !TryReadCircuit(out var circuitConfigured, out var circuitOpen)
                || !TryDoor(out var doorOpen, out var openDoors)
                || !TryGrating(out var gratingBlocked))
            {
                return new SafetySample { ReadFailed = true };
            }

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
            else if (circuitConfigured && circuitOpen)
            {
                blocking = "安全回路断开";
            }
            else if (doorOpen == true)
            {
                blocking = "安全门未关闭";
            }
            else if (gratingBlocked == true)
            {
                blocking = "安全光栅被遮挡";
            }

            return new SafetySample
            {
                ReadFailed = false,
                InputsComplete = complete,
                BlockingReason = blocking,
                EmergencyStop = eStop,
                SafetyCircuitConfigured = circuitConfigured,
                SafetyCircuitOpen = circuitConfigured && circuitOpen,
                Start = start,
                Stop = stop,
                Reset = reset,
                DoorOpen = doorOpen,
                OpenDoors = openDoors,
                GratingBlocked = gratingBlocked,
                DoorShield = ReadNamedDo(ShieldOutputs.SafetyDoorShielding) ?? false,
                GratingShield = ReadNamedDo(ShieldOutputs.GratingShielding) ?? false,
            };
        }
        catch (Exception)
        {
            return new SafetySample { ReadFailed = true };
        }
    }

    private bool TryAggregate(DiFuncType func, bool any, out bool value)
    {
        value = !any;
        var matched = _hardware.DigitalInputs.Where(input => input.Func == func).ToArray();
        if (matched.Length == 0)
        {
            value = false;
            return true;
        }

        if (any)
        {
            value = false;
            foreach (var input in matched)
            {
                var sample = ReadDiCore(input.Name);
                if (sample is null)
                {
                    return false;
                }

                if (sample.Value)
                {
                    value = true;
                }
            }

            return true;
        }

        value = true;
        foreach (var input in matched)
        {
            var sample = ReadDiCore(input.Name);
            if (sample is null)
            {
                return false;
            }

            if (!sample.Value)
            {
                value = false;
            }
        }

        return true;
    }

    private bool TryReadCircuit(out bool configured, out bool open)
    {
        configured = false;
        open = false;
        var circuit = _hardware.DigitalInputs.FirstOrDefault(item =>
            string.Equals(item.Name, SafetyInputNames.SafetyCircuitStatus, StringComparison.Ordinal));
        if (circuit is null)
        {
            return true;
        }

        configured = true;
        var sample = ReadDiCore(circuit.Name);
        if (sample is null)
        {
            return false;
        }

        open = sample != true;
        return true;
    }

    private bool TryDoor(out bool? doorOpen, out IReadOnlyList<string> openDoors)
    {
        doorOpen = false;
        openDoors = [];
        if (!_hardware.IsDoorEnable)
        {
            return true;
        }

        var doors = _hardware.DigitalInputs.Where(input => input.Func == DiFuncType.Door).ToArray();
        if (doors.Length == 0)
        {
            doorOpen = null;
            return true;
        }

        List<string>? opened = null;
        foreach (var door in doors)
        {
            var sample = ReadDiCore(door.Name);
            if (sample is null)
            {
                return false;
            }

            if (sample != true)
            {
                (opened ??= []).Add(door.Name);
            }
        }

        if (opened is not null)
        {
            doorOpen = true;
            openDoors = opened;
        }

        return true;
    }

    private bool TryGrating(out bool? blocked)
    {
        blocked = false;
        if (!_hardware.IsGratingEnable)
        {
            return true;
        }

        var gratings = _hardware.DigitalInputs.Where(input => input.Func == DiFuncType.Grating).ToArray();
        if (gratings.Length == 0)
        {
            blocked = null;
            return true;
        }

        var any = false;
        foreach (var grating in gratings)
        {
            var sample = ReadDiCore(grating.Name);
            if (sample is null)
            {
                return false;
            }

            if (sample == true)
            {
                any = true;
            }
        }

        blocked = any;
        return true;
    }

    private bool? ReadDiCore(string name)
    {
        if (ConnectionState != MotionConnectionState.Connected)
        {
            return null;
        }

        var input = _hardware.DigitalInputs.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.Ordinal));
        if (input is null)
        {
            return null;
        }

        if (input.Channel < 0 || input.Channel >= _hardware.MaxDi)
        {
            return null;
        }

        try
        {
            var raw = _card.Call(driver => driver.ReadInBit(_hardware.CardNo, (ushort)input.Channel));
            if (raw is not (0 or 1))
            {
                return null;
            }

            return ToLogical(raw == 0, input.ValueNegation);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool? ReadDoCore(string name)
    {
        if (ConnectionState != MotionConnectionState.Connected)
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

        if (output.Channel < 0 || output.Channel >= _hardware.MaxDo)
        {
            return null;
        }

        var raw = _card.Call(driver => driver.ReadOutBit(_hardware.CardNo, (ushort)output.Channel));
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
        if (ConnectionState != MotionConnectionState.Connected)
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
        if (ConnectionState != MotionConnectionState.Connected)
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
        var doorShield = _hardware.HasMachineSetting && !_hardware.IsDoorEnable;
        if (door is not null && !WriteChannel(door.Channel, doorShield, door.ValueNegation))
        {
            return OperationResult.Fail("写入安全门屏蔽输出失败。");
        }

        var grating = _hardware.DigitalOutputs.FirstOrDefault(item =>
            string.Equals(item.Name, ShieldOutputs.GratingShielding, StringComparison.Ordinal));
        var gratingShield = _hardware.HasMachineSetting && !_hardware.IsGratingEnable;
        if (grating is not null && !WriteChannel(grating.Channel, gratingShield, grating.ValueNegation))
        {
            return OperationResult.Fail("写入光栅屏蔽输出失败。");
        }

        return OperationResult.Ok();
    }

    private bool WriteChannel(int channel, bool logical, bool negation)
    {
        if (channel < 0 || channel >= _hardware.MaxDo)
        {
            return false;
        }

        var physicalHigh = PhysicalHigh(logical, negation);
        return _card.Call(driver => driver.WriteOutBit(_hardware.CardNo, (ushort)channel, (ushort)(physicalHigh ? 1 : 0))) == 0;
    }

    private static bool ToLogical(bool lowActiveRaw, bool negation) => lowActiveRaw ^ negation;

    private static bool PhysicalHigh(bool logical, bool negation)
    {
        var lowActive = logical ^ negation;
        return !lowActive;
    }

    private OperationResult PersistAxisFile(string axisName, double homeOffset)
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
            var suffix = 0;
            while (File.Exists(rolling))
            {
                suffix++;
                rolling = Path.Combine(backupDir, $"Axis.Json.{stamp}-{suffix}");
            }

            File.Copy(axisFile, rolling, overwrite: false);
            PruneAxisBackups(backupDir);
            WriteHomeOffset(axisFile, axisName, homeOffset);
            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return OperationResult.Fail($"写回 Axis.Json 失败：{ex.Message}");
        }
    }

    private static void WriteHomeOffset(string axisFile, string axisName, double homeOffset)
    {
        var root = JsonNode.Parse(File.ReadAllText(axisFile)) ?? throw new InvalidDataException("Axis.Json 无法解析。");
        foreach (var row in EnumerateAxisRows(root))
        {
            var name = row["Name"]?.GetValue<string>() ?? row["AxisName"]?.GetValue<string>();
            if (!string.Equals(name, axisName, StringComparison.Ordinal))
            {
                continue;
            }

            if (row["HomeProperty"] is JsonObject home)
            {
                home["HomeOffset"] = homeOffset;
            }
            else
            {
                row["HomeOffset"] = homeOffset;
            }

            var temp = axisFile + ".tmp";
            File.WriteAllText(temp, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, axisFile, overwrite: true);
            return;
        }
    }

    private static void PruneAxisBackups(string backupDir)
    {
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
    }

    private static IEnumerable<JsonObject> EnumerateAxisRows(JsonNode root)
    {
        if (root is JsonArray array)
        {
            foreach (var item in array.OfType<JsonObject>())
            {
                yield return item;
            }

            yield break;
        }

        if (root is not JsonObject obj)
        {
            yield break;
        }

        if (obj["$values"] is JsonArray values)
        {
            foreach (var item in values.OfType<JsonObject>())
            {
                yield return item;
            }

            yield break;
        }

        if (obj["Axes"] is JsonArray axes)
        {
            foreach (var item in axes.OfType<JsonObject>())
            {
                yield return item;
            }
        }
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
        double value = 0;
        var result = _card.Call(driver => driver.GetPositionUnit(_hardware.CardNo, (ushort)axis.Config.Channel, out value));
        position = value;
        if (result == 0)
        {
            failure = OperationResult.Ok();
            return true;
        }

        failure = FailAxis(axis, "读取位置失败。");
        return false;
    }

    private bool TryReadEncoder(AxisRuntime axis, out double encoder, out OperationResult failure)
    {
        double value = 0;
        var result = _card.Call(driver => driver.GetEncoderUnit(_hardware.CardNo, (ushort)axis.Config.Channel, out value));
        encoder = value;
        if (result == 0)
        {
            failure = OperationResult.Ok();
            return true;
        }

        failure = FailAxis(axis, "读取编码器失败。");
        return false;
    }

    private uint ReadIo(AxisRuntime axis) =>
        _card.Call(driver => driver.AxisIoStatus(_hardware.CardNo, (ushort)axis.Config.Channel));

    private bool RequireConnected(out OperationResult failure)
    {
        if (ConnectionState == MotionConnectionState.Connected)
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
        Volatile.Write(ref _lastError, message);
        SetState(MotionConnectionState.Failed);
        return OperationResult.Fail(message);
    }

    private static OperationResult FailAxis(AxisRuntime axis, string message)
    {
        axis.Error = message;
        return OperationResult.Fail(message);
    }

    private void StopQuiet(AxisRuntime axis, bool immediate = false) =>
        _card.Call(driver => driver.Stop(_hardware.CardNo, (ushort)axis.Config.Channel, immediate ? (ushort)1 : (ushort)0));

    private void CloseBoard()
    {
        try
        {
            _card.Call(driver => driver.EmergencyStop(_hardware.CardNo));
        }
        catch (Exception)
        {
        }

        try
        {
            _card.Call(driver => driver.BoardClose(_hardware.CardNo));
        }
        catch (Exception)
        {
        }

        ClearHomes();
        Volatile.Write(ref _heartbeatFailures, 0);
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
        var previous = (MotionConnectionState)Interlocked.Exchange(ref _state, (int)state);
        if (previous != state)
        {
            ConnectionStateChanged?.Invoke(state);
        }
    }

    private async Task<OperationResult> RunAsync(Func<Task<OperationResult>> body, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await body().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail("已取消。");
        }
    }

    private Task<OperationResult> RunAsync(Func<OperationResult> body, CancellationToken cancellationToken) =>
        RunAsync(() => Task.FromResult(body()), cancellationToken);

    private void RequestAxisStop(string axisName)
    {
        lock (_stopRequests)
        {
            _stopRequests[axisName] = ReadAxisStop(axisName) + 1;
        }
    }

    private int ReadAxisStop(string axisName)
    {
        lock (_stopRequests)
        {
            return _stopRequests.TryGetValue(axisName, out var value) ? value : 0;
        }
    }

    private bool StopRequested(string axisName, int estop, int axisStop) =>
        Volatile.Read(ref _emergencyStopEpoch) != estop || ReadAxisStop(axisName) != axisStop;

    private bool HasAlarm(AxisRuntime axis) => (ReadIo(axis) & AlarmBit) != 0;

    private bool TryHomeSpeeds(
        AxisRuntime axis,
        out HardwareSpeed raw,
        out HardwareSpeed applied,
        out double homeVel,
        out OperationResult failure)
    {
        raw = null!;
        applied = null!;
        homeVel = 0;
        var speedName = string.IsNullOrWhiteSpace(axis.Config.HomeSpeedName)
            ? _hardware.SpeedProfiles.FirstOrDefault()?.Name
            : axis.Config.HomeSpeedName;
        var speed = speedName is null ? null : _hardware.FindSpeed(speedName);
        if (speed is null)
        {
            failure = OperationResult.Fail($"轴 {axis.Config.Name} 的回零速度档不存在。");
            return false;
        }

        homeVel = speed.MoveVel;
        if (axis.Config.MaxVel > 0 && homeVel > axis.Config.MaxVel)
        {
            homeVel = axis.Config.MaxVel;
        }

        raw = CloneSpeed(speed, speed.StartVel, homeVel, speed.StopVel, speed.Acc, speed.Dec);
        applied = raw;
        if (axis.Config.HomeKind == AxisHomeKind.EtherCatServo && axis.Config.MotorType == 9)
        {
            applied = CloneSpeed(
                speed,
                ConvertKaifull(speed.StartVel, axis.Config.Equiv),
                ConvertKaifull(homeVel, axis.Config.Equiv),
                ConvertKaifull(speed.StopVel, axis.Config.Equiv),
                ConvertKaifull(speed.Acc, axis.Config.Equiv),
                ConvertKaifull(speed.Dec, axis.Config.Equiv));
        }

        failure = OperationResult.Ok();
        return true;
    }

    private static HardwareSpeed CloneSpeed(
        HardwareSpeed source,
        double startVel,
        double moveVel,
        double stopVel,
        double acc,
        double dec) => new()
    {
        Name = source.Name,
        MoveVel = moveVel,
        MaxVel = source.MaxVel,
        StartVel = startVel,
        StopVel = stopVel,
        Acc = acc,
        Dec = dec,
    };

    private static double ConvertKaifull(double value, double equiv)
    {
        var pulse = equiv > 0 ? equiv : 1.0;
        var k = Math.Round(10000.0 / pulse, 4);
        return Math.Round(value / pulse / 0.01 / k, 4);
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
