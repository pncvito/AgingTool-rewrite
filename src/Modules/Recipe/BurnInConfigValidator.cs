using System.Globalization;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Modules.Recipe;

/// <summary>
/// 结构校验。不读板卡，也不核对硬件名是否存在或软行程。
/// 同一步骤里，气缸名与 DO 名相同即视为指向同一输出。
/// </summary>
public sealed class BurnInConfigValidator : IBurnInConfigValidator
{
    public const double MinDelayMs = 0;

    public const double MaxDelayMs = 600_000;

    public const double MaxDurationHours = 10_000;

    /// <summary>0 留给 SPEC 的“小于等于 0 时按 4 秒”。上限 1 小时，与原校验一致。</summary>
    public const double MinSampleSeconds = 0;

    public const double MaxSampleSeconds = 3600;

    public const int MinRepeatTimes = 1;

    public const int MaxRepeatTimes = 10_000_000;

    private const int MinAxisIndex = 0;

    private const int MaxAxisIndex = 5;

    public BurnInValidationResult Validate(BurnInConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var errors = new List<BurnInValidationError>();
        ValidateDocument(config, errors);

        var tasks = config.Tasks ?? [];
        for (var index = 0; index < tasks.Count; index++)
        {
            if (tasks[index] is not { } task)
            {
                errors.Add(Error(index, null, $"第 {index + 1} 步无效。"));
                continue;
            }

            ValidateTask(task, index, errors);
        }

        ValidateAxes(config.EndStep, taskIndex: null, taskName: null, "收尾轴", requireSpeed: true, errors);
        ReportDuplicateAxes(config.EndStep, taskIndex: null, taskName: null, "收尾", "轴", errors);
        ValidateMutexGroups(config.MutexGroups, errors);
        return errors.Count == 0
            ? BurnInValidationResult.Valid
            : BurnInValidationResult.Invalid(errors.ToArray());
    }

    private static void ValidateDocument(BurnInConfig config, List<BurnInValidationError> errors)
    {
        if (!Enum.IsDefined(config.RunMode))
        {
            errors.Add(Error(null, null, "运行模式无效。"));
        }

        if (config.RunMode == RunMode.Cycle &&
            (config.RepeatTimes < MinRepeatTimes || config.RepeatTimes > MaxRepeatTimes))
        {
            errors.Add(Error(null, null, $"循环次数必须在 {MinRepeatTimes} 到 {MaxRepeatTimes} 之间。"));
        }

        if (config.RunMode == RunMode.Duration &&
            (!double.IsFinite(config.DurationHours) || config.DurationHours <= 0 || config.DurationHours > MaxDurationHours))
        {
            errors.Add(Error(null, null, $"计划时长必须大于 0 且不超过 {Format(MaxDurationHours)} 小时。"));
        }

        if (!double.IsFinite(config.AccuracyTolerance) || config.AccuracyTolerance < 0)
        {
            errors.Add(Error(null, null, "定位容差不能小于 0。"));
        }
        else if (config.AccuracyTolerance > 0 && config.AccuracySampleInterval < 1)
        {
            errors.Add(Error(null, null, "定位容差大于 0 时，抽检间隔必须大于等于 1。"));
        }

        var tasks = config.Tasks ?? [];
        var enabled = new List<int>();
        for (var index = 0; index < tasks.Count; index++)
        {
            if (tasks[index] is { Enabled: true })
            {
                enabled.Add(index);
            }
        }

        if (enabled.Count == 0)
        {
            errors.Add(Error(null, null, "没有启用的步骤。"));
            return;
        }

        if (!enabled.Any(index => HasEnabledAction(tasks[index]!)))
        {
            var index = enabled[0];
            errors.Add(Error(index, tasks[index]!.TaskName, "启用的步骤里没有动作。"));
        }
    }

    private static void ValidateTask(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        ValidateAxes(task.Axes, taskIndex, task.TaskName, "轴", requireSpeed: true, errors);
        ValidateAxes(task.SafeAxes, taskIndex, task.TaskName, "安全轴", requireSpeed: true, errors);
        ValidateSignals(task, taskIndex, errors);
        ValidateDuplicates(task, taskIndex, errors);
        ValidateReciprocatingAndSafe(task, taskIndex, errors);
        ValidateCylinderDoConflict(task, taskIndex, errors);
    }

    private static void ValidateSignals(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        foreach (var cylinder in task.Cylinders ?? [])
        {
            if (cylinder is null)
            {
                errors.Add(Error(taskIndex, task.TaskName, "气缸条目无效。"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(cylinder.CylinderName))
            {
                errors.Add(Error(taskIndex, task.TaskName, "气缸名称不能为空。"));
            }

            if (!IsDelayValid(cylinder.DelayMs))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("气缸", cylinder.CylinderName)}的延时必须在 {DelayRange()}。"));
            }
        }

        foreach (var signal in task.DoSignals ?? [])
        {
            if (signal is null)
            {
                errors.Add(Error(taskIndex, task.TaskName, "DO 条目无效。"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(signal.DoName))
            {
                errors.Add(Error(taskIndex, task.TaskName, "DO 名称不能为空。"));
            }

            if (!IsDelayValid(signal.DelayMs))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("DO", signal.DoName)}的延时必须在 {DelayRange()}。"));
            }
        }

        foreach (var signal in task.DiSignals ?? [])
        {
            if (signal is null)
            {
                errors.Add(Error(taskIndex, task.TaskName, "DI 条目无效。"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(signal.DiName))
            {
                errors.Add(Error(taskIndex, task.TaskName, "未选择 DI 信号"));
            }

            if (!double.IsFinite(signal.SampleSeconds) ||
                signal.SampleSeconds < MinSampleSeconds ||
                signal.SampleSeconds > MaxSampleSeconds)
            {
                errors.Add(Error(
                    taskIndex,
                    task.TaskName,
                    $"{Named("DI", signal.DiName)}的采样时间必须在 {Format(MinSampleSeconds)} 到 {Format(MaxSampleSeconds)} 秒之间。"));
            }

            if (signal.MinToggleCount < 0)
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("DI", signal.DiName)}的最少翻转次数不能小于 0。"));
            }

            if (signal.ExpectedLevel is not (-1 or 0 or 1))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("DI", signal.DiName)}的期望电平只能是 -1、0 或 1。"));
            }
        }
    }

    private static void ValidateDuplicates(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        ReportDuplicateAxes(task.Axes, taskIndex, task.TaskName, StepPrefix(taskIndex, task.TaskName), "轴", errors);
        ReportDuplicateAxes(task.SafeAxes, taskIndex, task.TaskName, StepPrefix(taskIndex, task.TaskName), "安全轴", errors);
        ReportDuplicateNames(task.Cylinders?.Select(item => item?.CylinderName), taskIndex, task.TaskName, "气缸", errors);
        ReportDuplicateNames(task.DoSignals?.Select(item => item?.DoName), taskIndex, task.TaskName, "DO", errors);
        ReportDuplicateNames(task.DiSignals?.Select(item => item?.DiName), taskIndex, task.TaskName, "DI", errors);
    }

    private static void ValidateReciprocatingAndSafe(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        var motion = new HashSet<string>(StringComparer.Ordinal);
        foreach (var axis in task.Axes ?? [])
        {
            if (axis is not null)
            {
                motion.Add(AxisKey(axis));
            }
        }

        foreach (var axis in task.SafeAxes ?? [])
        {
            if (axis is not null && motion.Contains(AxisKey(axis)))
            {
                errors.Add(Error(
                    taskIndex,
                    task.TaskName,
                    $"{StepPrefix(taskIndex, task.TaskName)}的{Named("轴", axis.AxisName)}不能同时作为往复轴和安全轴。"));
            }
        }
    }

    private static void ValidateCylinderDoConflict(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        var outputs = new List<string>();
        foreach (var signal in task.DoSignals ?? [])
        {
            var name = Clean(signal?.DoName);
            if (name.Length > 0)
            {
                outputs.Add(name);
            }
        }

        foreach (var cylinder in task.Cylinders ?? [])
        {
            var cylinderName = Clean(cylinder?.CylinderName);
            if (cylinderName.Length == 0)
            {
                continue;
            }

            var clash = outputs.FirstOrDefault(output => output.Equals(cylinderName, StringComparison.OrdinalIgnoreCase));
            if (clash is null)
            {
                continue;
            }

            errors.Add(Error(
                taskIndex,
                task.TaskName,
                $"{StepPrefix(taskIndex, task.TaskName)}的气缸「{cylinderName}」与 DO「{clash}」指向同一输出。"));
        }
    }

    private static void ValidateMutexGroups(IReadOnlyList<BurnInMutexGroup>? groups, List<BurnInValidationError> errors)
    {
        if (groups is null)
        {
            return;
        }

        foreach (var group in groups)
        {
            if (group is null)
            {
                errors.Add(Error(null, null, "互斥组条目无效。"));
                continue;
            }

            var groupName = Clean(group.GroupName);
            var role = groupName.Length == 0 ? "互斥组的轴" : $"互斥组「{groupName}」的轴";
            if (group.Axes is null)
            {
                continue;
            }

            foreach (var axis in group.Axes)
            {
                if (axis is null)
                {
                    errors.Add(Error(null, null, $"{role}条目无效。"));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(axis.AxisGroup))
                {
                    errors.Add(Error(null, null, $"{role}必须填写轴组。"));
                }

                if (!Enum.IsDefined(axis.LoadStatus))
                {
                    errors.Add(Error(null, null, $"{Named(role, axis.AxisName)}的负载状态无效。"));
                }

                if (axis.AxisIndex is < MinAxisIndex or > MaxAxisIndex)
                {
                    errors.Add(Error(null, null, $"{Named(role, axis.AxisName)}的索引必须在 {MinAxisIndex} 到 {MaxAxisIndex} 之间。"));
                }

                if (!double.IsFinite(axis.StartPos) || !double.IsFinite(axis.EndPos) || !double.IsFinite(axis.SafePos))
                {
                    errors.Add(Error(null, null, $"{Named(role, axis.AxisName)}的位置必须是有限数值。"));
                }
            }

            var scope = groupName.Length == 0 ? "互斥组" : $"互斥组「{groupName}」";
            ReportDuplicateAxes(group.Axes, taskIndex: null, taskName: null, scope, "轴", errors);
        }
    }

    private static void ValidateAxes(
        IReadOnlyList<BurnInAxis>? axes,
        int? taskIndex,
        string? taskName,
        string role,
        bool requireSpeed,
        List<BurnInValidationError> errors)
    {
        if (axes is null)
        {
            return;
        }

        foreach (var axis in axes)
        {
            if (axis is null)
            {
                errors.Add(Error(taskIndex, taskName, $"{role}条目无效。"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(axis.AxisGroup) || (requireSpeed && string.IsNullOrWhiteSpace(axis.SpeedName)))
            {
                errors.Add(Error(taskIndex, taskName, $"{Named(role, axis.AxisName)}必须填写轴组和速度档。"));
            }

            if (!Enum.IsDefined(axis.LoadStatus))
            {
                errors.Add(Error(taskIndex, taskName, $"{Named(role, axis.AxisName)}的负载状态无效。"));
            }

            if (axis.AxisIndex is < MinAxisIndex or > MaxAxisIndex)
            {
                errors.Add(Error(taskIndex, taskName, $"{Named(role, axis.AxisName)}的索引必须在 {MinAxisIndex} 到 {MaxAxisIndex} 之间。"));
            }

            if (!double.IsFinite(axis.StartPos) || !double.IsFinite(axis.EndPos) || !double.IsFinite(axis.SafePos))
            {
                errors.Add(Error(taskIndex, taskName, $"{Named(role, axis.AxisName)}的位置必须是有限数值。"));
            }
        }
    }

    private static void ReportDuplicateAxes(
        IReadOnlyList<BurnInAxis>? axes,
        int? taskIndex,
        string? taskName,
        string scope,
        string role,
        List<BurnInValidationError> errors)
    {
        if (axes is null)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var axis in axes)
        {
            if (axis is null || !seen.Add(AxisKey(axis)))
            {
                if (axis is not null)
                {
                    errors.Add(Error(taskIndex, taskName, $"{scope}里的{Named(role, axis.AxisName)}重复。"));
                }
            }
        }
    }

    private static void ReportDuplicateNames(
        IEnumerable<string?>? names,
        int taskIndex,
        string? taskName,
        string role,
        List<BurnInValidationError> errors)
    {
        if (names is null)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var clean = Clean(name);
            if (clean.Length == 0 || seen.Add(clean))
            {
                continue;
            }

            errors.Add(Error(taskIndex, taskName, $"{StepPrefix(taskIndex, taskName)}里的{role}「{clean}」重复。"));
        }
    }

    private static bool HasEnabledAction(BurnInTask task) =>
        (task.Axes ?? []).Any(axis => axis is { Enabled: true })
        || (task.SafeAxes ?? []).Any(axis => axis is { Enabled: true })
        || (task.Cylinders ?? []).Any(cylinder => cylinder is { Enabled: true })
        || (task.DoSignals ?? []).Any(signal => signal is { Enabled: true })
        || (task.DiSignals ?? []).Any(signal => signal is { Enabled: true });

    private static bool IsDelayValid(double delayMs) =>
        double.IsFinite(delayMs) && delayMs >= MinDelayMs && delayMs <= MaxDelayMs;

    private static string DelayRange() =>
        $"{Format(MinDelayMs)} 到 {Format(MaxDelayMs)} 毫秒之间";

    private static string AxisKey(BurnInAxis axis) =>
        Clean(axis.AxisGroup) + "\n" + axis.AxisIndex.ToString(CultureInfo.InvariantCulture);

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string StepPrefix(int taskIndex, string? taskName)
    {
        var name = Clean(taskName);
        return name.Length == 0 ? $"第 {taskIndex + 1} 步" : $"步骤「{name}」";
    }

    private static string Named(string role, string? name)
    {
        var clean = Clean(name);
        return clean.Length == 0 ? role : $"{role}「{clean}」";
    }

    private static string Clean(string? value) => value?.Trim() ?? "";

    private static BurnInValidationError Error(int? taskIndex, string? taskName, string message) =>
        new()
        {
            TaskIndex = taskIndex,
            TaskName = string.IsNullOrWhiteSpace(taskName) ? null : taskName.Trim(),
            Message = message,
        };
}
