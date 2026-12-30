using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Modules.Aging;

/// <summary>按 SPEC FR-16 顺序执行预检。试运行跳过 <see cref="PrecheckRules"/> 标明的步骤。</summary>
internal sealed class AgingPrecheck
{
    private const double SoftTravelMargin = 0.001;

    private readonly IMotionAdapter _motion;
    private readonly IAxisTravelStore _travel;
    private readonly IBurnInConfigValidator _validator;

    public AgingPrecheck(IMotionAdapter motion, IAxisTravelStore travel, IBurnInConfigValidator validator)
    {
        _motion = motion;
        _travel = travel;
        _validator = validator;
    }

    public async Task<OperationResult> RunAsync(
        BurnInConfig config,
        bool dryRun,
        Func<bool> stopRequested,
        CancellationToken cancellationToken)
    {
        foreach (PrecheckStep step in Enum.GetValues<PrecheckStep>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stopRequested())
            {
                return OperationResult.Fail(AgingReasons.StartCancelled);
            }

            if (dryRun && PrecheckRules.IsSkippedInDryRun(step))
            {
                continue;
            }

            var result = step switch
            {
                PrecheckStep.Connect => await ConnectAsync(dryRun, cancellationToken).ConfigureAwait(false),
                PrecheckStep.SafetyInputsConfigured => CheckSafetyInputsConfigured(),
                PrecheckStep.SafetySignalsReadable => CheckSafetySignals(),
                PrecheckStep.ShieldOutputs => CheckShields(),
                PrecheckStep.HardwareReferences => CheckHardware(config),
                PrecheckStep.SoftTravel => CheckSoftTravel(config),
                PrecheckStep.AxesIdle => CheckAxesIdle(),
                PrecheckStep.AxesHomed => CheckAxesHomed(config),
                PrecheckStep.ClearAlarmAndEnable => await EnableUsedAxesAsync(config, cancellationToken).ConfigureAwait(false),
                PrecheckStep.ResetCylinders => await ResetCylindersAsync(config, cancellationToken).ConfigureAwait(false),
                _ => OperationResult.Fail("未知的预检步骤。"),
            };

            if (!result.Success)
            {
                return result;
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> ConnectAsync(bool dryRun, CancellationToken cancellationToken)
    {
        if (_motion.IsConnected)
        {
            return OperationResult.Ok();
        }

        if (dryRun)
        {
            return OperationResult.Fail("试运行要求板卡已连接。");
        }

        var connected = await _motion.ConnectAsync(cancellationToken).ConfigureAwait(false);
        if (!connected.Success)
        {
            return OperationResult.Fail(string.IsNullOrWhiteSpace(connected.Message)
                ? "板卡连接失败。"
                : connected.Message);
        }

        return _motion.IsConnected
            ? OperationResult.Ok()
            : OperationResult.Fail("板卡连接失败。");
    }

    private OperationResult CheckSafetyInputsConfigured()
    {
        var warning = _motion.SafetyConfigWarning;
        return string.IsNullOrWhiteSpace(warning)
            ? OperationResult.Ok()
            : OperationResult.Fail(warning);
    }

    private OperationResult CheckSafetySignals()
    {
        var sample = _motion.ReadSafetySample();
        if (sample.ReadFailed)
        {
            return OperationResult.Fail("安全信号读取失败。");
        }

        if (!string.IsNullOrWhiteSpace(sample.BlockingReason))
        {
            return OperationResult.Fail(sample.BlockingReason);
        }

        return OperationResult.Ok();
    }

    private OperationResult CheckShields()
    {
        var config = _motion.Config;
        var doorMustStayOff = !config.HasMachineSetting || config.IsDoorEnable;
        if (doorMustStayOff && _motion.ReadDo(ShieldOutputs.SafetyDoorShielding) == true)
        {
            return OperationResult.Fail("安全门屏蔽输出已打开，不能开始老化。");
        }

        var gratingMustStayOff = !config.HasMachineSetting || config.IsGratingEnable;
        if (gratingMustStayOff && _motion.ReadDo(ShieldOutputs.GratingShielding) == true)
        {
            return OperationResult.Fail("光栅屏蔽输出已打开，不能开始老化。");
        }

        return OperationResult.Ok();
    }

    private OperationResult CheckHardware(BurnInConfig config)
    {
        var validation = _validator.Validate(config);
        if (!validation.IsValid)
        {
            var first = validation.Errors.Count > 0 ? validation.Errors[0].Message : "老化配置校验失败。";
            return OperationResult.Fail(first);
        }

        var projection = _motion.Config;
        foreach (var task in EnabledTasks(config))
        {
            var physicalAxes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var axis in EnabledAxes(task.Axes).Concat(EnabledAxes(task.SafeAxes)))
            {
                var resolved = ResolveAxis(projection, axis);
                if (!resolved.Success)
                {
                    return resolved;
                }

                if (!physicalAxes.Add(resolved.Message))
                {
                    return OperationResult.Fail($"步骤「{task.TaskName}」重复引用轴 {resolved.Message}。");
                }

                var speed = CheckSpeed(projection, axis.SpeedName);
                if (!speed.Success)
                {
                    return speed;
                }
            }

            foreach (var cylinder in EnabledCylinders(task.Cylinders))
            {
                if (!projection.Cylinders.Any(item => NamesEqual(item.Name, cylinder.CylinderName)))
                {
                    return OperationResult.Fail($"气缸不存在：{cylinder.CylinderName}");
                }
            }

            foreach (var signal in EnabledDo(task.DoSignals))
            {
                if (!projection.DigitalOutputs.Any(item => NamesEqual(item.Name, signal.DoName)))
                {
                    return OperationResult.Fail($"DO 不存在：{signal.DoName}");
                }
            }

            foreach (var signal in EnabledDi(task.DiSignals))
            {
                if (!projection.DigitalInputs.Any(item => NamesEqual(item.Name, signal.DiName)))
                {
                    return OperationResult.Fail($"DI 不存在：{signal.DiName}");
                }
            }

            var conflict = CylinderDoConflict(task);
            if (conflict is not null)
            {
                return OperationResult.Fail(conflict);
            }
        }

        foreach (var axis in FinishAxes(config))
        {
            var resolved = ResolveAxis(projection, axis);
            if (!resolved.Success)
            {
                return resolved;
            }

            var speed = CheckSpeed(projection, axis.SpeedName);
            if (!speed.Success)
            {
                return speed;
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult CheckSoftTravel(BurnInConfig config)
    {
        IReadOnlyDictionary<string, AxisTravel> travels;
        try
        {
            travels = _travel.Load();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail($"读取软行程失败：{ex.Message}");
        }

        // 原版按轴角色校验：往复轴查起点/终点，安全轴查安全位，收尾轴查回起点位置。
        // 重写版实际只会把轴移到这些位置，因此按同样角色检查，避免把未使用的坐标误拦。
        foreach (var (axis, label, position) in SoftTravelTargets(config))
        {
            var name = ResolvedName(_motion.Config, axis);
            if (name is null || !TryFindTravel(travels, name, out var travel))
            {
                continue;
            }

            if (position < travel.Min - SoftTravelMargin || position > travel.Max + SoftTravelMargin)
            {
                return OperationResult.Fail(
                    $"轴 {name} 的{label} {position} 超出软行程 [{travel.Min}, {travel.Max}]。");
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult CheckAxesIdle()
    {
        foreach (var status in _motion.ReadAxisStatuses())
        {
            if (status.Moving)
            {
                return OperationResult.Fail($"轴 {status.Name} 正在运动。");
            }
        }

        return OperationResult.Ok();
    }

    private OperationResult CheckAxesHomed(BurnInConfig config)
    {
        foreach (var name in UsedAxisNames(config))
        {
            if (!_motion.IsAxisHomed(name))
            {
                return OperationResult.Fail($"轴 {name} 未回零。");
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> EnableUsedAxesAsync(BurnInConfig config, CancellationToken cancellationToken)
    {
        foreach (var name in UsedAxisNames(config))
        {
            var enabled = await _motion.EnableAxisAsync(name, cancellationToken).ConfigureAwait(false);
            if (!enabled.Success)
            {
                return OperationResult.Fail(string.IsNullOrWhiteSpace(enabled.Message)
                    ? $"轴 {name} 使能失败。"
                    : enabled.Message);
            }
        }

        return OperationResult.Ok();
    }

    private async Task<OperationResult> ResetCylindersAsync(BurnInConfig config, CancellationToken cancellationToken)
    {
        foreach (var name in UsedCylinderNames(config))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(AgingLimits.CylinderResetTimeoutSeconds));
            try
            {
                var retracted = await _motion.CylinderRetractAsync(name, waitForSensor: true, timeout.Token)
                    .ConfigureAwait(false);
                if (!retracted.Success)
                {
                    return OperationResult.Fail(string.IsNullOrWhiteSpace(retracted.Message)
                        ? $"气缸 {name} 复位失败。"
                        : retracted.Message);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return OperationResult.Fail($"气缸 {name} 复位超时（{AgingLimits.CylinderResetTimeoutSeconds} 秒）。");
            }
        }

        return OperationResult.Ok();
    }

    internal static IEnumerable<BurnInTask> EnabledTasks(BurnInConfig config) =>
        (config.Tasks ?? []).Where(task => task is { Enabled: true });

    internal static IEnumerable<BurnInAxis> EnabledAxes(IEnumerable<BurnInAxis>? axes) =>
        (axes ?? []).Where(axis => axis is { Enabled: true });

    internal static IEnumerable<BurnInCylinder> EnabledCylinders(IEnumerable<BurnInCylinder>? cylinders) =>
        (cylinders ?? []).Where(item => item is { Enabled: true });

    internal static IEnumerable<BurnInDoSignal> EnabledDo(IEnumerable<BurnInDoSignal>? signals) =>
        (signals ?? []).Where(item => item is { Enabled: true });

    internal static IEnumerable<BurnInDiSignal> EnabledDi(IEnumerable<BurnInDiSignal>? signals) =>
        (signals ?? []).Where(item => item is { Enabled: true });

    internal static IEnumerable<BurnInAxis> FinishAxes(BurnInConfig config)
    {
        if (config.SkipsFinishMove)
        {
            return [];
        }

        if (config.EndStep is { Count: > 0 })
        {
            return EnabledAxes(config.EndStep);
        }

        return EnabledTasks(config).SelectMany(task => EnabledAxes(task.Axes));
    }

    internal static IEnumerable<BurnInAxis> UsedAxes(BurnInConfig config) =>
        EnabledTasks(config)
            .SelectMany(task => EnabledAxes(task.Axes).Concat(EnabledAxes(task.SafeAxes)))
            .Concat(FinishAxes(config));

    internal static IEnumerable<(BurnInAxis Axis, string Label, double Position)> SoftTravelTargets(BurnInConfig config)
    {
        foreach (var task in EnabledTasks(config))
        {
            foreach (var axis in EnabledAxes(task.Axes))
            {
                yield return (axis, "起点", axis.StartPos);
                yield return (axis, "终点", axis.EndPos);
            }

            foreach (var axis in EnabledAxes(task.SafeAxes))
            {
                yield return (axis, "安全位", axis.SafePos);
            }
        }

        foreach (var axis in FinishAxes(config))
        {
            yield return (axis, "收尾回起点位置", axis.StartPos);
        }
    }

    internal IReadOnlyList<string> UsedAxisNames(BurnInConfig config)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var axis in UsedAxes(config))
        {
            var name = ResolvedName(_motion.Config, axis);
            if (name is not null && seen.Add(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    internal static IReadOnlyList<string> UsedCylinderNames(BurnInConfig config)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cylinder in EnabledTasks(config).SelectMany(task => EnabledCylinders(task.Cylinders)))
        {
            if (seen.Add(cylinder.CylinderName))
            {
                names.Add(cylinder.CylinderName);
            }
        }

        return names;
    }

    internal static IReadOnlyList<string> UsedDoNames(BurnInConfig config)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var signal in EnabledTasks(config).SelectMany(task => EnabledDo(task.DoSignals)))
        {
            if (seen.Add(signal.DoName))
            {
                names.Add(signal.DoName);
            }
        }

        return names;
    }

    internal static OperationResult ResolveAxis(MotionConfigProjection projection, BurnInAxis axis)
    {
        var group = projection.AxisGroups.FirstOrDefault(item => NamesEqual(item.Name, axis.AxisGroup));
        if (group is null)
        {
            return OperationResult.Fail($"轴组不存在：{axis.AxisGroup}");
        }

        if (axis.AxisIndex < 0 || axis.AxisIndex >= group.Axes.Count)
        {
            return OperationResult.Fail($"轴组 {axis.AxisGroup} 没有索引 {axis.AxisIndex}。");
        }

        var name = group.Axes[axis.AxisIndex];
        if (!projection.Axes.Any(item => NamesEqual(item.Name, name)))
        {
            return OperationResult.Fail($"轴不存在：{name}");
        }

        if (!string.IsNullOrWhiteSpace(axis.AxisName) && !NamesEqual(axis.AxisName, name))
        {
            return OperationResult.Fail($"轴组 {axis.AxisGroup} 索引 {axis.AxisIndex} 不是轴 {axis.AxisName}。");
        }

        return OperationResult.Ok(name);
    }

    internal static string? ResolvedName(MotionConfigProjection projection, BurnInAxis axis)
    {
        var resolved = ResolveAxis(projection, axis);
        return resolved.Success ? resolved.Message : null;
    }

    private static OperationResult CheckSpeed(MotionConfigProjection projection, string speedName)
    {
        var speed = projection.Speeds.FirstOrDefault(item => NamesEqual(item.Name, speedName));
        if (speed is null)
        {
            return OperationResult.Fail($"速度档不存在：{speedName}");
        }

        return speed.MoveVel > 0
            ? OperationResult.Ok()
            : OperationResult.Fail($"速度档 {speedName} 的 MoveVel 必须大于 0。");
    }

    private static string? CylinderDoConflict(BurnInTask task)
    {
        var outputs = EnabledDo(task.DoSignals).Select(item => item.DoName).ToList();
        foreach (var cylinder in EnabledCylinders(task.Cylinders))
        {
            var clash = outputs.FirstOrDefault(output =>
                output.Equals(cylinder.CylinderName, StringComparison.OrdinalIgnoreCase));
            if (clash is not null)
            {
                return $"步骤「{task.TaskName}」的气缸「{cylinder.CylinderName}」与 DO「{clash}」指向同一输出。";
            }
        }

        return null;
    }

    private static bool TryFindTravel(
        IReadOnlyDictionary<string, AxisTravel> travels,
        string axisName,
        out AxisTravel travel)
    {
        if (travels.TryGetValue(axisName, out travel!))
        {
            return true;
        }

        foreach (var pair in travels)
        {
            if (NamesEqual(pair.Key, axisName))
            {
                travel = pair.Value;
                return true;
            }
        }

        travel = null!;
        return false;
    }

    private static bool NamesEqual(string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal);
}
