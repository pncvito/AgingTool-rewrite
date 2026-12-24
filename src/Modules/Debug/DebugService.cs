using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using Serilog;

namespace AgingTool.Modules.Debug;

/// <summary>
/// 适配器之上的手动调试。老化、急停、安全回路、未连接时禁止运动和输出；
/// 回零或寻限位进行中只允许停止。开门或光栅遮挡时限制点动与定位速度。
/// </summary>
public sealed class DebugService : IDebugService
{
    internal const double SoftTravelMargin = 0.001;

    private static readonly TimeSpan FindPollInterval = TimeSpan.FromMilliseconds(20);

    private readonly IMotionAdapter _motion;
    private readonly IAgingEngine _aging;
    private readonly IAlarmService _alarms;
    private readonly IAxisTravelStore _travel;
    private readonly IOperationLog? _operationLog;
    private readonly IAuthService? _auth;
    private readonly IBurnInConfigStore? _recipes;
    private readonly TimeProvider _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly ILogger _log;
    private readonly object _gate = new();
    private readonly AsyncLocal<bool> _exclusiveOwner = new();

    private ExclusiveKind _exclusive;
    private CancellationTokenSource? _exclusiveCts;

    public DebugService(
        IMotionAdapter motion,
        IAgingEngine aging,
        IAlarmService alarms,
        IAxisTravelStore travel,
        IOperationLog? operationLog = null,
        IAuthService? auth = null,
        IBurnInConfigStore? recipes = null,
        TimeProvider? clock = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(aging);
        ArgumentNullException.ThrowIfNull(alarms);
        ArgumentNullException.ThrowIfNull(travel);
        _motion = motion;
        _aging = aging;
        _alarms = alarms;
        _travel = travel;
        _operationLog = operationLog;
        _auth = auth;
        _recipes = recipes;
        _clock = clock ?? TimeProvider.System;
        _delay = delay ?? DefaultDelayAsync;
        _log = logger ?? Log.Logger;
    }

    public bool IsHoming
    {
        get
        {
            lock (_gate)
            {
                return _exclusive == ExclusiveKind.Homing;
            }
        }
    }

    public bool IsFindingTravel
    {
        get
        {
            lock (_gate)
            {
                return _exclusive == ExclusiveKind.FindingTravel;
            }
        }
    }

    public DebugGate GetGate()
    {
        var snapshot = ReadGate();
        return new DebugGate
        {
            MotionAllowed = snapshot.MotionAllowed,
            OutputAllowed = snapshot.OutputAllowed,
            SpeedLimited = snapshot.SpeedLimited,
            Message = snapshot.Message,
        };
    }

    public SoftTravelCheck CheckSoftTravel(string axisName, double targetPosition)
    {
        if (string.IsNullOrWhiteSpace(axisName) || !double.IsFinite(targetPosition))
        {
            return SoftTravelCheck.Unreadable;
        }

        IReadOnlyDictionary<string, AxisTravel> travels;
        try
        {
            travels = _travel.Load();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "读取软行程失败。");
            return SoftTravelCheck.Unreadable;
        }

        if (!TryFindTravel(travels, axisName, out var travel))
        {
            return SoftTravelCheck.NotRecorded;
        }

        if (targetPosition < travel.Min - SoftTravelMargin || targetPosition > travel.Max + SoftTravelMargin)
        {
            return SoftTravelCheck.Outside;
        }

        return SoftTravelCheck.Inside;
    }

    public Task<OperationResult> HomeAsync(string axisName, CancellationToken cancellationToken = default) =>
        RunExclusiveAsync(
            ExclusiveKind.Homing,
            "回零",
            axisName,
            cancellationToken,
            async token =>
            {
                var ready = RequireAxisReady(axisName, AxisReadyKind.HomeOrFind);
                if (!ready.Success)
                {
                    return ready;
                }

                return await _motion.HomeAxisAsync(axisName, token).ConfigureAwait(false);
            });

    public Task<OperationResult> SetZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "设零点",
            axisName,
            cancellationToken,
            () =>
            {
                var ready = RequireAxisReady(axisName, AxisReadyKind.Motion);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                return _motion.SetAxisZeroAsync(axisName, persistAxisJson, cancellationToken);
            });

    public Task<OperationResult> ClearFaultAsync(string axisName, CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "清除故障",
            axisName,
            cancellationToken,
            () =>
            {
                var ready = RequireAxisReady(axisName, AxisReadyKind.Motion);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                return _motion.ClearAxisAlarmAsync(axisName, cancellationToken);
            });

    public Task<OperationResult> ClearAllFaultsAsync(CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "清除全部故障",
            null,
            cancellationToken,
            async () =>
            {
                var gate = RequireMotionAllowed();
                if (!gate.Success)
                {
                    return gate;
                }

                foreach (var axis in _motion.Config.Axes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var cleared = await _motion.ClearAxisAlarmAsync(axis.Name, cancellationToken).ConfigureAwait(false);
                    if (!cleared.Success)
                    {
                        return cleared;
                    }
                }

                return OperationResult.Ok();
            });

    public Task<OperationResult> EnableAsync(string axisName, CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "使能",
            axisName,
            cancellationToken,
            () =>
            {
                var ready = RequireAxisReady(axisName, AxisReadyKind.Motion);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                return _motion.EnableAxisAsync(axisName, cancellationToken);
            });

    public Task<OperationResult> JogStartAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "点动",
            $"{axisName} {direction} {velocity}",
            cancellationToken,
            () =>
            {
                var ready = RequireAxisReady(axisName, AxisReadyKind.Motion);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                if (!TryClampVelocity(velocity, out var issued, out var speedError))
                {
                    return Task.FromResult(OperationResult.Fail(speedError));
                }

                return _motion.JogAsync(axisName, direction, issued, cancellationToken);
            });

    public Task<OperationResult> JogStopAsync(string axisName, CancellationToken cancellationToken = default) =>
        RunStopAsync(
            "点动停止",
            axisName,
            cancellationToken,
            () => StopJogWithEscalationAsync(axisName, cancellationToken));

    public Task<OperationResult> MoveRelativeAsync(
        string axisName,
        double distance,
        double velocity,
        CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "相对运动",
            $"{axisName} {distance} {velocity}",
            cancellationToken,
            () => MoveAsync(axisName, distance, velocity, relative: true, cancellationToken));

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        double velocity,
        CancellationToken cancellationToken = default) =>
        RunMotionAsync(
            "绝对运动",
            $"{axisName} {position} {velocity}",
            cancellationToken,
            () => MoveAsync(axisName, position, velocity, relative: false, cancellationToken));

    public Task<OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default) =>
        RunStopAsync(
            "停止所有电机",
            null,
            cancellationToken,
            () => StopAllWithEscalationAsync(cancellationToken));

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        CancellationToken cancellationToken = default) =>
        RunOutputAsync(
            "气缸伸出",
            cylinderName,
            cancellationToken,
            () =>
            {
                var ready = RequireCylinderReady(cylinderName);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                return _motion.CylinderExtendAsync(cylinderName, waitForSensor: true, cancellationToken);
            });

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        CancellationToken cancellationToken = default) =>
        RunOutputAsync(
            "气缸缩回",
            cylinderName,
            cancellationToken,
            () =>
            {
                var ready = RequireCylinderReady(cylinderName);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                return _motion.CylinderRetractAsync(cylinderName, waitForSensor: true, cancellationToken);
            });

    public Task<OperationResult> CylinderActAsync(
        string cylinderName,
        CancellationToken cancellationToken = default) =>
        RunOutputAsync(
            "气缸动作",
            cylinderName,
            cancellationToken,
            () =>
            {
                var ready = RequireCylinderReady(cylinderName);
                if (!ready.Success)
                {
                    return Task.FromResult(ready);
                }

                return _motion.CylinderActAsync(cylinderName, cancellationToken);
            });

    public Task<OperationResult> WriteOutputAsync(
        string name,
        bool on,
        CancellationToken cancellationToken = default) =>
        RunOutputAsync(
            "写输出",
            $"{name}={(on ? "开" : "关")}",
            cancellationToken,
            () =>
            {
                var gate = RequireOutputAllowed();
                if (!gate.Success)
                {
                    return Task.FromResult(gate);
                }

                if (string.IsNullOrWhiteSpace(name))
                {
                    return Task.FromResult(OperationResult.Fail("输出名不能为空。"));
                }

                if (on && IsShieldOutput(name) && ShieldMustStayOff(name))
                {
                    return Task.FromResult(OperationResult.Fail("检测启用时，对应屏蔽输出只能关不能开。"));
                }

                return _motion.WriteDoAsync(name, on, cancellationToken);
            });

    public async Task<FindTravelResult> FindAxisTravelAsync(
        string axisName,
        double safetyDistance = DebugDefaults.FindTravelSafetyDistance,
        double maxTravel = DebugDefaults.FindTravelMaxDistance,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await RunExclusiveFindAsync(
                    axisName,
                    safetyDistance,
                    maxTravel,
                    cancellationToken)
                .ConfigureAwait(false);
            Audit("寻限位", axisName, result.Success, result.Message);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var cancelled = FindTravelResult.Fail("已取消。");
            Audit("寻限位", axisName, false, cancelled.Message);
            return cancelled;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "寻限位失败。");
            var failed = FindTravelResult.Fail(string.IsNullOrWhiteSpace(ex.Message) ? "寻限位失败。" : ex.Message);
            Audit("寻限位", axisName, false, failed.Message);
            return failed;
        }
    }

    private async Task<FindTravelResult> RunExclusiveFindAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken)
    {
        if (!TryBeginExclusive(ExclusiveKind.FindingTravel, cancellationToken, out var linked, out var busy))
        {
            return FindTravelResult.Fail(busy);
        }

        _exclusiveOwner.Value = true;
        try
        {
            return await FindAxisTravelCoreAsync(axisName, safetyDistance, maxTravel, linked.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            _exclusiveOwner.Value = false;
            EndExclusive(linked);
        }
    }

    private async Task<FindTravelResult> FindAxisTravelCoreAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(axisName))
        {
            return FindTravelResult.Fail("轴名不能为空。");
        }

        if (!double.IsFinite(safetyDistance) || safetyDistance < 0)
        {
            return FindTravelResult.Fail("安全距离无效。");
        }

        if (!double.IsFinite(maxTravel) || maxTravel <= 0)
        {
            return FindTravelResult.Fail("最大寻找行程无效。");
        }

        var ready = RequireAxisReady(axisName, AxisReadyKind.HomeOrFind);
        if (!ready.Success)
        {
            return FindTravelResult.Fail(ready.Message);
        }

        if (!_motion.IsAxisHomed(axisName))
        {
            return FindTravelResult.Fail($"轴 {axisName} 未回零，请先回零。");
        }

        if (IsSafetyAxis(axisName))
        {
            return FindTravelResult.Fail($"轴 {axisName} 是安全轴，不寻限位。");
        }

        var status = _motion.GetAxisStatus(axisName);
        if (status is null)
        {
            return FindTravelResult.Fail($"轴不存在：{axisName}");
        }

        if (status.Moving)
        {
            return FindTravelResult.Fail($"轴 {axisName} 正在运动。");
        }

        if (!TryClampVelocity(FindJogVelocity(), out var velocity, out var speedError))
        {
            return FindTravelResult.Fail(speedError);
        }

        var positive = await SeekLimitAsync(
                axisName,
                JogDirection.Positive,
                safetyDistance,
                maxTravel,
                velocity,
                cancellationToken)
            .ConfigureAwait(false);
        if (!positive.Success)
        {
            return FindTravelResult.Fail(positive.Message);
        }

        var negative = await SeekLimitAsync(
                axisName,
                JogDirection.Negative,
                safetyDistance,
                maxTravel,
                velocity,
                cancellationToken)
            .ConfigureAwait(false);
        if (!negative.Success)
        {
            return FindTravelResult.Fail(negative.Message);
        }

        var min = negative.Position;
        var max = positive.Position;
        if (min > max)
        {
            (min, max) = (max, min);
        }

        if (max - min <= SoftTravelMargin)
        {
            return FindTravelResult.Fail($"轴 {axisName} 行程过小。");
        }

        var saved = await _travel.SaveAxisAsync(
                axisName,
                new AxisTravel
                {
                    Min = min,
                    Max = max,
                    Source = "FindLimit",
                    UpdatedAt = _clock.GetUtcNow(),
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (!saved.Success)
        {
            return FindTravelResult.Fail(saved.Message);
        }

        return FindTravelResult.Ok(min, max, $"轴 {axisName} 寻限位完成。");
    }

    private async Task<(bool Success, string Message, double Position)> SeekLimitAsync(
        string axisName,
        JogDirection direction,
        double safetyDistance,
        double maxTravel,
        double velocity,
        CancellationToken cancellationToken)
    {
        var startStatus = _motion.GetAxisStatus(axisName);
        if (startStatus is null)
        {
            return (false, $"轴不存在：{axisName}", 0);
        }

        var start = startStatus.CommandPosition;
        var jog = await _motion.JogAsync(axisName, direction, velocity, cancellationToken).ConfigureAwait(false);
        if (!jog.Success)
        {
            return (false, jog.Message, 0);
        }

        var jogStarted = true;
        var stopCompleted = false;
        var hit = false;
        double limitPosition = start;
        try
        {
            var deadline = _clock.GetUtcNow() + TimeSpan.FromSeconds(MotionLimits.MoveTimeoutSeconds);
            while (_clock.GetUtcNow() < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var blocked = RequireFindContinue();
                if (!blocked.Success)
                {
                    return (false, blocked.Message, 0);
                }

                var status = _motion.GetAxisStatus(axisName);
                if (status is null)
                {
                    return (false, $"轴不存在：{axisName}", 0);
                }

                if ((direction == JogDirection.Positive && status.PositiveLimit)
                    || (direction == JogDirection.Negative && status.NegativeLimit))
                {
                    hit = true;
                    limitPosition = status.CommandPosition;
                    break;
                }

                if (Math.Abs(status.CommandPosition - start) >= maxTravel)
                {
                    break;
                }

                await _delay(FindPollInterval, cancellationToken).ConfigureAwait(false);
            }

            var stopped = await StopAxisOrEscalateAsync(axisName, CancellationToken.None).ConfigureAwait(false);
            stopCompleted = stopped.Success;
            if (!stopped.Success)
            {
                return (false, stopped.Message, 0);
            }

            if (!hit)
            {
                var side = direction == JogDirection.Positive ? "正" : "负";
                return (false, $"轴 {axisName} 未找到{side}限位。", 0);
            }

            var retract = direction == JogDirection.Positive
                ? limitPosition - safetyDistance
                : limitPosition + safetyDistance;
            var moved = await _motion.MoveAbsoluteAtVelocityAsync(
                    axisName,
                    retract,
                    velocity,
                    waitForInPosition: true,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!moved.Success)
            {
                return (false, moved.Message, 0);
            }

            var after = _motion.GetAxisStatus(axisName);
            var position = after?.CommandPosition ?? retract;
            return (true, "", position);
        }
        finally
        {
            if (jogStarted && !stopCompleted)
            {
                await StopSeekAxisAsync(axisName).ConfigureAwait(false);
            }
        }
    }

    private async Task<OperationResult> MoveAsync(
        string axisName,
        double targetOrDistance,
        double velocity,
        bool relative,
        CancellationToken cancellationToken)
    {
        var ready = RequireAxisReady(axisName, AxisReadyKind.Motion);
        if (!ready.Success)
        {
            return ready;
        }

        if (!double.IsFinite(targetOrDistance))
        {
            return OperationResult.Fail(relative ? "距离无效。" : "位置无效。");
        }

        if (!TryClampVelocity(velocity, out var issued, out var speedError))
        {
            return OperationResult.Fail(speedError);
        }

        var status = _motion.GetAxisStatus(axisName);
        if (status is null)
        {
            return OperationResult.Fail($"轴不存在：{axisName}");
        }

        var target = relative ? status.CommandPosition + targetOrDistance : targetOrDistance;
        var travel = CheckSoftTravel(axisName, target);
        if (travel == SoftTravelCheck.Unreadable)
        {
            return OperationResult.Fail("读取软行程失败，不能下发运动。");
        }

        // 相对或绝对越界由调用方先查 CheckSoftTravel，再按界面确认结果决定是否下发。
        return relative
            ? await _motion.MoveRelativeAtVelocityAsync(
                    axisName,
                    targetOrDistance,
                    issued,
                    waitForInPosition: false,
                    cancellationToken)
                .ConfigureAwait(false)
            : await _motion.MoveAbsoluteAtVelocityAsync(
                    axisName,
                    targetOrDistance,
                    issued,
                    waitForInPosition: false,
                    cancellationToken)
                .ConfigureAwait(false);
    }

    private async Task<OperationResult> StopJogWithEscalationAsync(
        string axisName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(axisName))
        {
            return OperationResult.Fail("轴名不能为空。");
        }

        if (!_motion.IsConnected)
        {
            return OperationResult.Fail(DisconnectedMessage());
        }

        var attempts = 1 + MotionLimits.JogStopRetryCount;
        OperationResult last = OperationResult.Fail("点动停止失败。");
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            last = await TryStopAxisAsync(axisName, cancellationToken).ConfigureAwait(false);
            if (last.Success && AxisConfirmedStopped(axisName))
            {
                return last.Message.Length == 0 ? OperationResult.Ok() : last;
            }
        }

        return await EscalateEmergencyStopAsync(
                $"轴 {axisName} 点动停止失败，已全轴急停。",
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OperationResult> StopAllWithEscalationAsync(CancellationToken cancellationToken)
    {
        CancelExclusive();

        if (!_motion.IsConnected)
        {
            return OperationResult.Fail(DisconnectedMessage());
        }

        try
        {
            var stopped = await _motion.StopAllAxesAsync(cancellationToken).ConfigureAwait(false);
            if (stopped.Success && AllAxesConfirmedStopped())
            {
                return stopped.Message.Length == 0 ? OperationResult.Ok() : stopped;
            }
        }
        catch (AxisStopUnconfirmedException ex)
        {
            _log.Warning(ex, "全轴减速停无法确认停稳。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "全轴减速停失败。");
        }

        return await EscalateEmergencyStopAsync("轴停止失败，已全轴急停。", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OperationResult> StopAxisOrEscalateAsync(string axisName, CancellationToken cancellationToken)
    {
        var stopped = await TryStopAxisAsync(axisName, cancellationToken).ConfigureAwait(false);
        if (stopped.Success && AxisConfirmedStopped(axisName))
        {
            return stopped;
        }

        return await EscalateEmergencyStopAsync(
                $"轴 {axisName} 停止失败，已全轴急停。",
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<OperationResult> TryStopAxisAsync(string axisName, CancellationToken cancellationToken)
    {
        try
        {
            return await _motion.StopAxisAsync(axisName, cancellationToken).ConfigureAwait(false);
        }
        catch (AxisStopUnconfirmedException ex)
        {
            _log.Warning(ex, "轴 {Axis} 减速停无法确认停稳。", axisName);
            return OperationResult.Fail(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "轴 {Axis} 减速停失败。", axisName);
            return OperationResult.Fail(string.IsNullOrWhiteSpace(ex.Message) ? "减速停失败。" : ex.Message);
        }
    }

    private async Task StopSeekAxisAsync(string axisName)
    {
        try
        {
            var stopped = await StopAxisOrEscalateAsync(axisName, CancellationToken.None).ConfigureAwait(false);
            if (!stopped.Success)
            {
                _log.Warning("寻限位中途停轴失败：{Message}", stopped.Message);
            }
        }
        catch (Exception ex)
        {
            _log.Error(ex, "寻限位中途停轴异常。");
            try
            {
                var emergency = await _motion.EmergencyStopAllAsync(CancellationToken.None).ConfigureAwait(false);
                if (!emergency.Success)
                {
                    _alarms.Raise(
                        AlarmCode.EmergencyStopCommandFailed,
                        AlarmSeverity.Critical,
                        string.IsNullOrWhiteSpace(emergency.Message) ? "全轴急停失败。" : emergency.Message);
                }
                else
                {
                    _alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Critical, $"轴 {axisName} 寻限位中途停止失败，已全轴急停。");
                }
            }
            catch (Exception emergency)
            {
                _log.Error(emergency, "寻限位中途急停失败。");
                _alarms.Raise(AlarmCode.EmergencyStopCommandFailed, AlarmSeverity.Critical, "全轴急停失败。");
            }
        }
    }

    private async Task<OperationResult> EscalateEmergencyStopAsync(string message, CancellationToken cancellationToken)
    {
        OperationResult emergency;
        try
        {
            emergency = await _motion.EmergencyStopAllAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error(ex, "全轴急停异常。");
            emergency = OperationResult.Fail("全轴急停失败。");
        }

        if (!emergency.Success)
        {
            _alarms.Raise(
                AlarmCode.EmergencyStopCommandFailed,
                AlarmSeverity.Critical,
                string.IsNullOrWhiteSpace(emergency.Message) ? "全轴急停失败。" : emergency.Message);
            return OperationResult.Fail(
                string.IsNullOrWhiteSpace(emergency.Message) ? message : $"{message}{emergency.Message}");
        }

        _alarms.Raise(AlarmCode.AxisAlarm, AlarmSeverity.Critical, message);
        return OperationResult.Fail(message);
    }

    private async Task<OperationResult> RunExclusiveAsync(
        ExclusiveKind kind,
        string action,
        string? detail,
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<OperationResult>> body)
    {
        if (!TryBeginExclusive(kind, cancellationToken, out var linked, out var busy))
        {
            var refused = OperationResult.Fail(busy);
            Audit(action, detail, false, refused.Message);
            return refused;
        }

        _exclusiveOwner.Value = true;
        try
        {
            return await RunLoggedAsync(action, detail, linked.Token, () => body(linked.Token)).ConfigureAwait(false);
        }
        finally
        {
            _exclusiveOwner.Value = false;
            EndExclusive(linked);
        }
    }

    private Task<OperationResult> RunMotionAsync(
        string action,
        string? detail,
        CancellationToken cancellationToken,
        Func<Task<OperationResult>> body) =>
        RunLoggedAsync(action, detail, cancellationToken, body);

    private Task<OperationResult> RunOutputAsync(
        string action,
        string? detail,
        CancellationToken cancellationToken,
        Func<Task<OperationResult>> body) =>
        RunLoggedAsync(action, detail, cancellationToken, body);

    private Task<OperationResult> RunStopAsync(
        string action,
        string? detail,
        CancellationToken cancellationToken,
        Func<Task<OperationResult>> body) =>
        RunLoggedAsync(action, detail, cancellationToken, body);

    private async Task<OperationResult> RunLoggedAsync(
        string action,
        string? detail,
        CancellationToken cancellationToken,
        Func<Task<OperationResult>> body)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await body().ConfigureAwait(false);
            Audit(action, detail, result.Success, result.Message);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            var cancelled = OperationResult.Fail("已取消。");
            Audit(action, detail, false, cancelled.Message);
            return cancelled;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "{Action}失败。", action);
            var failed = OperationResult.Fail(string.IsNullOrWhiteSpace(ex.Message) ? $"{action}失败。" : ex.Message);
            Audit(action, detail, false, failed.Message);
            return failed;
        }
    }

    private OperationResult RequireAxisReady(string axisName, AxisReadyKind kind)
    {
        if (string.IsNullOrWhiteSpace(axisName))
        {
            return OperationResult.Fail("轴名不能为空。");
        }

        var gate = kind == AxisReadyKind.HomeOrFind ? RequireHomeOrFindAllowed() : RequireMotionAllowed();
        if (!gate.Success)
        {
            return gate;
        }

        if (_motion.GetAxisStatus(axisName) is null && !_motion.Config.Axes.Any(axis =>
                string.Equals(axis.Name, axisName, StringComparison.Ordinal)))
        {
            return OperationResult.Fail($"轴不存在：{axisName}");
        }

        return OperationResult.Ok();
    }

    private OperationResult RequireCylinderReady(string cylinderName)
    {
        if (string.IsNullOrWhiteSpace(cylinderName))
        {
            return OperationResult.Fail("气缸名不能为空。");
        }

        return RequireOutputAllowed();
    }

    private OperationResult RequireMotionAllowed()
    {
        var snapshot = ReadGate();
        if (!snapshot.MotionAllowed)
        {
            return OperationResult.Fail(snapshot.Message ?? "当前禁止手动运动。");
        }

        return OperationResult.Ok();
    }

    private OperationResult RequireOutputAllowed()
    {
        var snapshot = ReadGate();
        if (!snapshot.OutputAllowed)
        {
            return OperationResult.Fail(snapshot.Message ?? "当前禁止手动输出。");
        }

        return OperationResult.Ok();
    }

    private OperationResult RequireHomeOrFindAllowed()
    {
        var motion = RequireMotionAllowed();
        if (!motion.Success)
        {
            return motion;
        }

        var snapshot = ReadGate();
        if (snapshot.DoorOrGratingTripped)
        {
            return OperationResult.Fail("安全门打开或光栅遮挡，禁止回零和寻限位。");
        }

        if (!string.IsNullOrWhiteSpace(_motion.SafetyConfigWarning))
        {
            return OperationResult.Fail(_motion.SafetyConfigWarning);
        }

        return OperationResult.Ok();
    }

    private OperationResult RequireFindContinue()
    {
        if (!_motion.IsConnected)
        {
            return OperationResult.Fail(DisconnectedMessage());
        }

        var sample = SafeSample();
        if (sample.ReadFailed)
        {
            return OperationResult.Fail("安全输入读取失败。");
        }

        if (sample.EmergencyStop || AlarmActive(AlarmCode.EmergencyStop))
        {
            return OperationResult.Fail("急停已按下，寻限位已停止。");
        }

        if (sample.SafetyCircuitConfigured && sample.SafetyCircuitOpen
            || AlarmActive(AlarmCode.SafetyInterlock))
        {
            return OperationResult.Fail("安全回路断开，寻限位已停止。");
        }

        if (IsDoorOrGratingTripped(sample))
        {
            return OperationResult.Fail("安全门打开或光栅遮挡，寻限位已停止。");
        }

        if (IsAgingActive(SafeAgingState()))
        {
            return OperationResult.Fail("老化进行中，寻限位已停止。");
        }

        return OperationResult.Ok();
    }

    private GateSnapshot ReadGate()
    {
        ExclusiveKind exclusive;
        lock (_gate)
        {
            exclusive = _exclusive;
        }

        if (!_motion.IsConnected)
        {
            return GateSnapshot.Blocked(DisconnectedMessage());
        }

        if (exclusive != ExclusiveKind.None && !_exclusiveOwner.Value)
        {
            var busy = exclusive == ExclusiveKind.Homing
                ? "回零进行中，只允许停止。"
                : "寻限位进行中，只允许停止。";
            return GateSnapshot.Blocked(busy);
        }

        var aging = SafeAgingState();
        if (IsAgingActive(aging))
        {
            return GateSnapshot.Blocked("老化进行中，禁止手动运动与输出。");
        }

        var sample = SafeSample();
        if (sample.ReadFailed || AlarmActive(AlarmCode.SafetyReadFailed))
        {
            return GateSnapshot.Blocked("安全输入读取失败，禁止手动运动与输出。");
        }

        if (sample.EmergencyStop || AlarmActive(AlarmCode.EmergencyStop))
        {
            return GateSnapshot.Blocked("急停已按下，禁止手动运动与输出。");
        }

        if (sample.SafetyCircuitConfigured && sample.SafetyCircuitOpen
            || AlarmActive(AlarmCode.SafetyInterlock))
        {
            return GateSnapshot.Blocked("安全回路断开，禁止手动运动与输出。");
        }

        if (!sample.InputsComplete)
        {
            var reason = string.IsNullOrWhiteSpace(sample.BlockingReason)
                ? "安全输入缺失，禁止手动运动与输出。"
                : sample.BlockingReason;
            return GateSnapshot.Blocked(reason);
        }

        var tripped = IsDoorOrGratingTripped(sample);
        return new GateSnapshot
        {
            MotionAllowed = true,
            OutputAllowed = true,
            SpeedLimited = tripped,
            DoorOrGratingTripped = tripped,
            Message = tripped ? "安全门打开或光栅遮挡，手动速度已限制。" : null,
        };
    }

    private bool TryClampVelocity(double velocity, out double issued, out string error)
    {
        issued = 0;
        if (!double.IsFinite(velocity) || velocity <= 0)
        {
            error = "速度必须大于 0。";
            return false;
        }

        var max = MaxConfiguredVelocity();
        issued = velocity;
        if (max > 0 && issued > max)
        {
            issued = max;
        }

        if (ReadGate().SpeedLimited && max > 0)
        {
            var limited = max * MotionLimits.DoorOpenSpeedRatio;
            if (issued > limited)
            {
                issued = limited;
            }
        }

        error = "";
        return true;
    }

    private double MaxConfiguredVelocity()
    {
        double max = 0;
        foreach (var speed in _motion.Config.Speeds)
        {
            if (speed.MaxVel > max)
            {
                max = speed.MaxVel;
            }
        }

        return max;
    }

    private double FindJogVelocity()
    {
        var max = MaxConfiguredVelocity();
        return max > 0 ? Math.Min(10, max) : 10;
    }

    private bool AxisConfirmedStopped(string axisName)
    {
        var status = _motion.GetAxisStatus(axisName);
        return status is not null && !status.Moving;
    }

    private bool AllAxesConfirmedStopped()
    {
        foreach (var status in _motion.ReadAxisStatuses())
        {
            if (status.Moving)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsSafetyAxis(string axisName)
    {
        if (_recipes is null)
        {
            return false;
        }

        try
        {
            var loaded = _recipes.Load();
            foreach (var task in loaded.Config.Tasks)
            {
                foreach (var axis in task.SafeAxes)
                {
                    if (AxisNameEquals(axis.AxisName, axisName))
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "读取老化配置以判断安全轴失败。");
        }

        return false;
    }

    private bool ShieldMustStayOff(string name)
    {
        var config = _motion.Config;
        if (string.Equals(name, ShieldOutputs.SafetyDoorShielding, StringComparison.Ordinal))
        {
            return config.IsDoorEnable;
        }

        if (string.Equals(name, ShieldOutputs.GratingShielding, StringComparison.Ordinal))
        {
            return config.IsGratingEnable;
        }

        return false;
    }

    private static bool IsShieldOutput(string name) =>
        string.Equals(name, ShieldOutputs.SafetyDoorShielding, StringComparison.Ordinal)
        || string.Equals(name, ShieldOutputs.GratingShielding, StringComparison.Ordinal);

    private bool IsDoorOrGratingTripped(SafetySample sample)
    {
        var config = _motion.Config;
        var door = config.IsDoorEnable && sample.DoorOpen == true && !sample.DoorShield;
        var grating = config.IsGratingEnable && sample.GratingBlocked == true && !sample.GratingShield;
        return door || grating;
    }

    private SafetySample SafeSample()
    {
        try
        {
            return _motion.ReadSafetySample();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "读取安全输入异常。");
            return new SafetySample { ReadFailed = true };
        }
    }

    private AgingEngineState SafeAgingState()
    {
        try
        {
            return _aging.State;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "读取老化状态失败。");
            return AgingEngineState.Running;
        }
    }

    private bool AlarmActive(AlarmCode code)
    {
        try
        {
            return _alarms.IsActive(code);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "读取告警状态失败。");
            return true;
        }
    }

    private string DisconnectedMessage()
    {
        var last = _motion.LastError;
        if (!string.IsNullOrWhiteSpace(last))
        {
            return last;
        }

        return _motion.ConnectionState == MotionConnectionState.Resetting
            ? "板卡正在复位，视为未连接。"
            : "板卡未连接。";
    }

    private bool TryBeginExclusive(
        ExclusiveKind kind,
        CancellationToken cancellationToken,
        out CancellationTokenSource linked,
        out string busy)
    {
        lock (_gate)
        {
            if (_exclusive != ExclusiveKind.None)
            {
                linked = null!;
                busy = _exclusive == ExclusiveKind.Homing
                    ? "回零进行中，只允许停止。"
                    : "寻限位进行中，只允许停止。";
                return false;
            }

            var gate = ReadGateUnlockedForExclusiveStart();
            if (!gate.Success)
            {
                linked = null!;
                busy = gate.Message;
                return false;
            }

            _exclusive = kind;
            _exclusiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked = _exclusiveCts;
            busy = "";
            return true;
        }
    }

    private OperationResult ReadGateUnlockedForExclusiveStart()
    {
        // 调用方已持有 _gate，且此时 _exclusive 仍为 None。
        if (!_motion.IsConnected)
        {
            return OperationResult.Fail(DisconnectedMessage());
        }

        var aging = SafeAgingState();
        if (IsAgingActive(aging))
        {
            return OperationResult.Fail("老化进行中，禁止手动运动与输出。");
        }

        return OperationResult.Ok();
    }

    private void EndExclusive(CancellationTokenSource linked)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_exclusiveCts, linked))
            {
                _exclusive = ExclusiveKind.None;
                _exclusiveCts = null;
            }
        }

        linked.Dispose();
    }

    private void CancelExclusive()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _exclusiveCts;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Audit(string action, string? detail, bool success, string? message)
    {
        if (_operationLog is null)
        {
            return;
        }

        try
        {
            _operationLog.Record(new OperationLogWrite
            {
                Category = "手动调试",
                Action = action,
                Detail = CombineDetail(detail, message),
                Success = success,
                UserName = _auth?.Current?.UserName,
            });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "写入调试操作日志失败。");
        }
    }

    private static string? CombineDetail(string? detail, string? message)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return string.IsNullOrWhiteSpace(message) ? null : message;
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return detail;
        }

        return detail + "；" + message;
    }

    private static bool TryFindTravel(
        IReadOnlyDictionary<string, AxisTravel> travels,
        string axisName,
        out AxisTravel travel)
    {
        if (travels.TryGetValue(axisName, out var found))
        {
            travel = found;
            return true;
        }

        foreach (var pair in travels)
        {
            if (AxisNameEquals(pair.Key, axisName))
            {
                travel = pair.Value;
                return true;
            }
        }

        travel = new AxisTravel();
        return false;
    }

    private static bool AxisNameEquals(string? left, string right) =>
        !string.IsNullOrWhiteSpace(left) && left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private static bool IsAgingActive(AgingEngineState state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;

    private static Task DefaultDelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, cancellationToken);

    private enum ExclusiveKind
    {
        None = 0,
        Homing = 1,
        FindingTravel = 2,
    }

    private enum AxisReadyKind
    {
        Motion = 0,
        HomeOrFind = 1,
    }

    private readonly struct GateSnapshot
    {
        public bool MotionAllowed { get; init; }

        public bool OutputAllowed { get; init; }

        public bool SpeedLimited { get; init; }

        public bool DoorOrGratingTripped { get; init; }

        public string? Message { get; init; }

        public static GateSnapshot Blocked(string message) => new()
        {
            MotionAllowed = false,
            OutputAllowed = false,
            Message = message,
        };
    }
}
