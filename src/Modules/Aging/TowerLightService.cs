using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Safety;
using Serilog;

namespace AgingTool.Modules.Aging;

/// <summary>
/// 三色灯与蜂鸣器。严重告警，或故障停机且仍有未清除错误时红灯加蜂鸣；
/// 老化运行中且无严重告警时绿灯；其余黄灯。消音只关蜂鸣器。
/// 状态不变时按 <see cref="SafetyLimits.TowerRewriteInterval"/> 重写输出。
/// 严重度按活动告警逐条判断，不依赖 <see cref="IAlarmService.IsActive"/>。
/// </summary>
public sealed class TowerLightService
{
    private readonly IMotionAdapter _motion;
    private readonly IAlarmService _alarms;
    private readonly IAgingEngine _engine;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly object _gate = new();

    private TowerPattern? _lastPattern;
    private DateTimeOffset _lastWriteAt;
    private bool _outputsOff = true;

    public TowerLightService(IMotionAdapter motion, IAlarmService alarms, IAgingEngine engine)
        : this(motion, alarms, engine, TimeProvider.System, null)
    {
    }

    internal TowerLightService(
        IMotionAdapter motion,
        IAlarmService alarms,
        IAgingEngine engine,
        TimeProvider clock,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(alarms);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(clock);
        _motion = motion;
        _alarms = alarms;
        _engine = engine;
        _clock = clock;
        _log = logger ?? Log.Logger;
    }

    public Task RefreshAsync(CancellationToken cancellationToken = default) =>
        ApplyAsync(Decide(), force: false, cancellationToken);

    /// <summary>板卡重新连接后立刻重写灯和蜂鸣器，不等待 5 秒重写间隔。</summary>
    internal void InvalidateOutputs()
    {
        lock (_gate)
        {
            _lastPattern = null;
            _outputsOff = true;
        }
    }

    public Task TurnOffAsync(CancellationToken cancellationToken = default) =>
        ApplyAsync(TowerPattern.Off, force: true, cancellationToken);

    internal TowerPattern Decide()
    {
        var active = _alarms.Active;
        var critical = HasSeverity(active, AlarmSeverity.Critical);
        var unclearedError = HasAtLeast(active, AlarmSeverity.Error);
        var state = ReadEngineState();
        var faultWithError = state == AgingEngineState.Faulted && unclearedError;

        if (critical || faultWithError)
        {
            return new TowerPattern(Green: false, Yellow: false, Red: true, Buzzer: !_alarms.IsMuted);
        }

        if (state == AgingEngineState.Running)
        {
            return new TowerPattern(Green: true, Yellow: false, Red: false, Buzzer: false);
        }

        return new TowerPattern(Green: false, Yellow: true, Red: false, Buzzer: false);
    }

    private async Task ApplyAsync(TowerPattern pattern, bool force, CancellationToken cancellationToken)
    {
        if (!_motion.IsConnected)
        {
            return;
        }

        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (!force
                && !_outputsOff
                && _lastPattern == pattern
                && now - _lastWriteAt < SafetyLimits.TowerRewriteInterval)
            {
                return;
            }
        }

        var wrote = await WriteAsync(TowerLightOutputs.TriColorGreenLight, pattern.Green, cancellationToken)
            .ConfigureAwait(false);
        wrote &= await WriteAsync(TowerLightOutputs.TriColorYellowLight, pattern.Yellow, cancellationToken)
            .ConfigureAwait(false);
        wrote &= await WriteAsync(TowerLightOutputs.TriColorRedLight, pattern.Red, cancellationToken)
            .ConfigureAwait(false);
        wrote &= await WriteAsync(TowerLightOutputs.Buzzer, pattern.Buzzer, cancellationToken).ConfigureAwait(false);

        lock (_gate)
        {
            if (!wrote)
            {
                _lastPattern = null;
                _outputsOff = true;
                return;
            }

            _lastPattern = pattern;
            _lastWriteAt = now;
            _outputsOff = pattern == TowerPattern.Off;
        }
    }

    private async Task<bool> WriteAsync(string name, bool value, CancellationToken cancellationToken)
    {
        if (!HasOutput(name))
        {
            return true;
        }

        try
        {
            var result = await _motion.WriteDoAsync(name, value, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                _log.Warning("写三色灯输出 {Output} 失败：{Message}", name, result.Message);
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Warning(ex, "写三色灯输出 {Output} 异常。", name);
            return false;
        }
    }

    private bool HasOutput(string name)
    {
        foreach (var output in _motion.Config.DigitalOutputs)
        {
            if (string.Equals(output.Name, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private AgingEngineState? ReadEngineState()
    {
        try
        {
            return _engine.State;
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "读取老化状态失败，三色灯按空闲处理。");
            return null;
        }
    }

    private static bool HasSeverity(IReadOnlyList<AlarmInfo> active, AlarmSeverity severity)
    {
        foreach (var alarm in active)
        {
            if (alarm.Severity == severity)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAtLeast(IReadOnlyList<AlarmInfo> active, AlarmSeverity minimum)
    {
        foreach (var alarm in active)
        {
            if (alarm.Severity >= minimum)
            {
                return true;
            }
        }

        return false;
    }

    internal readonly record struct TowerPattern(bool Green, bool Yellow, bool Red, bool Buzzer)
    {
        public static TowerPattern Off { get; } = new(false, false, false, false);
    }
}
