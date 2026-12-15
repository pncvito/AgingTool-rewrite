using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Modules.Recipe;

/// <summary>
/// 结构校验。不读板卡，也不核对硬件名或软行程（那是预检的事）。
/// 同一步骤里，气缸名与 DO 名相同即视为指向同一输出。
/// </summary>
public sealed class BurnInConfigValidator : IBurnInConfigValidator
{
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

        ValidateAxes(config.EndStep, taskIndex: null, taskName: null, "收尾轴", errors);

        var groups = config.MutexGroups ?? [];
        foreach (var group in groups)
        {
            if (group is null)
            {
                errors.Add(Error(null, null, "互斥组条目无效。"));
                continue;
            }

            var groupName = Clean(group.GroupName);
            var role = groupName.Length == 0 ? "互斥组的轴" : $"互斥组「{groupName}」的轴";
            ValidateAxes(group.Axes, taskIndex: null, taskName: null, role, errors);
        }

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

        if (!double.IsFinite(config.DurationHours))
        {
            errors.Add(Error(null, null, "计划时长必须是有限数值。"));
        }

        if (!double.IsFinite(config.AccuracyTolerance))
        {
            errors.Add(Error(null, null, "定位容差必须是有限数值。"));
        }
    }

    private static void ValidateTask(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        var taskName = task.TaskName;
        ValidateAxes(task.Axes, taskIndex, taskName, "轴", errors);
        ValidateAxes(task.SafeAxes, taskIndex, taskName, "安全轴", errors);
        ValidateSignals(task, taskIndex, errors);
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

            if (!double.IsFinite(cylinder.DelayMs))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("气缸", cylinder.CylinderName)}的延时必须是有限数值。"));
            }
        }

        foreach (var signal in task.DoSignals ?? [])
        {
            if (signal is null)
            {
                errors.Add(Error(taskIndex, task.TaskName, "DO 条目无效。"));
                continue;
            }

            if (!double.IsFinite(signal.DelayMs))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("DO", signal.DoName)}的延时必须是有限数值。"));
            }
        }

        foreach (var signal in task.DiSignals ?? [])
        {
            if (signal is null)
            {
                errors.Add(Error(taskIndex, task.TaskName, "DI 条目无效。"));
                continue;
            }

            if (!double.IsFinite(signal.SampleSeconds))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("DI", signal.DiName)}的采样时间必须是有限数值。"));
            }

            if (signal.ExpectedLevel is not (-1 or 0 or 1))
            {
                errors.Add(Error(taskIndex, task.TaskName, $"{Named("DI", signal.DiName)}的期望电平只能是 -1、0 或 1。"));
            }
        }
    }

    private static void ValidateCylinderDoConflict(BurnInTask task, int taskIndex, List<BurnInValidationError> errors)
    {
        var outputs = new List<string>();
        foreach (var signal in task.DoSignals ?? [])
        {
            if (signal is null)
            {
                continue;
            }

            var name = Clean(signal.DoName);
            if (name.Length > 0)
            {
                outputs.Add(name);
            }
        }

        foreach (var cylinder in task.Cylinders ?? [])
        {
            if (cylinder is null)
            {
                continue;
            }

            var cylinderName = Clean(cylinder.CylinderName);
            if (cylinderName.Length == 0)
            {
                continue;
            }

            var clash = outputs.FirstOrDefault(output =>
                output.Equals(cylinderName, StringComparison.OrdinalIgnoreCase));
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

    private static void ValidateAxes(
        IReadOnlyList<BurnInAxis>? axes,
        int? taskIndex,
        string? taskName,
        string role,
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

            if (!Enum.IsDefined(axis.LoadStatus))
            {
                errors.Add(Error(taskIndex, taskName, $"{Named(role, axis.AxisName)}的负载状态无效。"));
            }

            if (axis.AxisIndex is < MinAxisIndex or > MaxAxisIndex)
            {
                errors.Add(Error(
                    taskIndex,
                    taskName,
                    $"{Named(role, axis.AxisName)}的索引必须在 {MinAxisIndex} 到 {MaxAxisIndex} 之间。"));
            }

            if (!double.IsFinite(axis.StartPos) || !double.IsFinite(axis.EndPos) || !double.IsFinite(axis.SafePos))
            {
                errors.Add(Error(taskIndex, taskName, $"{Named(role, axis.AxisName)}的位置必须是有限数值。"));
            }
        }
    }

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
