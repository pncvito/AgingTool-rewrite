using System.IO;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Modules.Recipe;

/// <summary>
/// 把读入的配置整理成可保存的形状：空字符串替代 null，列表里的 null 条目按位置报错。
/// </summary>
internal static class BurnInConfigShape
{
    public static void EnsureNoNullItems(BurnInConfig config)
    {
        var tasks = config.Tasks ?? [];
        for (var taskIndex = 0; taskIndex < tasks.Count; taskIndex++)
        {
            if (tasks[taskIndex] is not { } task)
            {
                throw NullItem($"Tasks[{taskIndex}]");
            }

            var path = $"Tasks[{taskIndex}]";
            EnsureAxes(task.Axes, path + ".Axes");
            EnsureAxes(task.SafeAxes, path + ".SafeAxes");
            EnsureItems(task.Cylinders, path + ".Cylinders");
            EnsureItems(task.DiSignals, path + ".DiSignals");
            EnsureItems(task.DoSignals, path + ".DoSignals");
        }

        var groups = config.MutexGroups ?? [];
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            if (groups[groupIndex] is not { } group)
            {
                throw NullItem($"MutexGroups[{groupIndex}]");
            }

            EnsureAxes(group.Axes, $"MutexGroups[{groupIndex}].Axes");
        }

        EnsureAxes(config.EndStep, "EndStep");
    }

    public static void ReplaceNullStrings(BurnInConfig config)
    {
        foreach (var task in config.Tasks ?? [])
        {
            if (task is null)
            {
                continue;
            }

            task.TaskName ??= "";
            ReplaceAxisStrings(task.Axes);
            ReplaceAxisStrings(task.SafeAxes);
            foreach (var cylinder in task.Cylinders ?? [])
            {
                if (cylinder is null)
                {
                    continue;
                }

                cylinder.CylinderName ??= "";
                cylinder.Remark ??= "";
            }

            foreach (var signal in task.DiSignals ?? [])
            {
                if (signal is null)
                {
                    continue;
                }

                signal.DiName ??= "";
                signal.Remark ??= "";
            }

            foreach (var signal in task.DoSignals ?? [])
            {
                if (signal is null)
                {
                    continue;
                }

                signal.DoName ??= "";
                signal.Remark ??= "";
            }
        }

        foreach (var group in config.MutexGroups ?? [])
        {
            if (group is null)
            {
                continue;
            }

            group.GroupName ??= "";
            ReplaceAxisStrings(group.Axes);
        }

        ReplaceAxisStrings(config.EndStep);
    }

    private static void EnsureAxes(IReadOnlyList<BurnInAxis>? axes, string path)
    {
        if (axes is null)
        {
            return;
        }

        for (var index = 0; index < axes.Count; index++)
        {
            if (axes[index] is null)
            {
                throw NullItem($"{path}[{index}]");
            }
        }
    }

    private static void EnsureItems<T>(IReadOnlyList<T>? items, string path)
        where T : class
    {
        if (items is null)
        {
            return;
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (items[index] is null)
            {
                throw NullItem($"{path}[{index}]");
            }
        }
    }

    private static void ReplaceAxisStrings(IReadOnlyList<BurnInAxis>? axes)
    {
        if (axes is null)
        {
            return;
        }

        foreach (var axis in axes)
        {
            if (axis is null)
            {
                continue;
            }

            axis.AxisGroup ??= "";
            axis.AxisName ??= "";
            axis.SpeedName ??= "";
            axis.MutexGroup ??= "";
            axis.Remark ??= "";
        }
    }

    private static InvalidDataException NullItem(string path) =>
        new($"BurnIn.json 的 {path} 是空条目。");
}
