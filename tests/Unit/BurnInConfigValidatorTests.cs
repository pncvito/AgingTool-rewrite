using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Tests.Unit;

public class BurnInConfigValidatorTests
{
    private readonly BurnInConfigValidator _validator = new();

    [Fact]
    public void Empty_config_is_rejected()
    {
        var result = _validator.Validate(new BurnInConfig());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Message.Contains("没有启用的步骤", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_steps_and_steps_without_actions_are_rejected()
    {
        var disabled = _validator.Validate(new BurnInConfig
        {
            Tasks = [new BurnInTask { TaskName = "停用", Enabled = false, Axes = [Axis("G", "X")] }],
        });
        var idle = _validator.Validate(new BurnInConfig
        {
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "空步",
                    Axes = [new BurnInAxis { AxisGroup = "G", AxisName = "X", SpeedName = "WorkSpeed", Enabled = false }],
                },
            ],
        });

        Assert.Contains(disabled.Errors, error => error.Message.Contains("没有启用的步骤", StringComparison.Ordinal));
        Assert.Contains(idle.Errors, error => error.TaskIndex == 0 && error.Message.Contains("没有动作", StringComparison.Ordinal));
    }

    [Fact]
    public void A_step_with_one_enabled_action_is_valid()
    {
        Assert.True(_validator.Validate(Cycle(Axis("G", "X"))).IsValid);
    }

    [Fact]
    public void Cycle_mode_rejects_non_positive_repeat_times()
    {
        var config = Cycle(Axis("G", "X"));
        config.RepeatTimes = 0;

        var error = Assert.Single(_validator.Validate(config).Errors);

        Assert.Null(error.TaskIndex);
        Assert.Contains("循环次数", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duration_mode_allows_zero_repeat_times_and_checks_the_hour_range()
    {
        var config = Cycle(Axis("G", "X"));
        config.RunMode = RunMode.Duration;
        config.RepeatTimes = 0;
        config.DurationHours = 1;
        Assert.True(_validator.Validate(config).IsValid);

        config.DurationHours = 0;
        Assert.Contains(_validator.Validate(config).Errors, error => error.Message.Contains("计划时长", StringComparison.Ordinal));

        config.DurationHours = BurnInConfigValidator.MaxDurationHours;
        Assert.True(_validator.Validate(config).IsValid);

        config.DurationHours = BurnInConfigValidator.MaxDurationHours + 1;
        Assert.Contains(_validator.Validate(config).Errors, error => error.Message.Contains("10000", StringComparison.Ordinal));
    }

    [Fact]
    public void Negative_tolerance_and_a_positive_tolerance_with_a_short_interval_are_rejected()
    {
        var negative = Cycle(Axis("G", "X"));
        negative.AccuracyTolerance = -0.1;
        Assert.Contains(_validator.Validate(negative).Errors, error => error.Message.Contains("定位容差", StringComparison.Ordinal));

        var interval = Cycle(Axis("G", "X"));
        interval.AccuracyTolerance = 0.2;
        interval.AccuracySampleInterval = 0;
        Assert.Contains(_validator.Validate(interval).Errors, error => error.Message.Contains("抽检间隔", StringComparison.Ordinal));

        var skipped = Cycle(Axis("G", "X"));
        skipped.AccuracyTolerance = 0;
        skipped.AccuracySampleInterval = 0;
        Assert.True(_validator.Validate(skipped).IsValid);
    }

    [Fact]
    public void An_axis_needs_a_group_and_a_speed_name()
    {
        var config = Cycle(new BurnInAxis { AxisName = "X", SpeedName = "" });

        var error = Assert.Single(_validator.Validate(config).Errors);

        Assert.Equal(0, error.TaskIndex);
        Assert.Contains("轴组和速度档", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mutex_axis_needs_a_group_but_not_a_speed_name()
    {
        var missing = Cycle(Axis("G", "X"));
        missing.MutexGroups = [new BurnInMutexGroup { GroupName = "Table", Axes = [new BurnInAxis { SpeedName = "" }] }];
        Assert.Contains(_validator.Validate(missing).Errors, error => error.TaskIndex is null && error.Message.Contains("必须填写轴组", StringComparison.Ordinal));

        var present = Cycle(Axis("G", "X"));
        present.MutexGroups = [new BurnInMutexGroup { GroupName = "Table", Axes = [new BurnInAxis { AxisGroup = "G", SpeedName = "" }] }];
        Assert.True(_validator.Validate(present).IsValid);
    }

    [Fact]
    public void Duplicate_axes_cylinders_do_and_di_are_rejected()
    {
        var config = Cycle(Axis("G", "X"));
        config.Tasks[0].Axes.Add(Axis("G", "X"));
        config.Tasks[0].Cylinders = [new BurnInCylinder { CylinderName = "Clamp" }, new BurnInCylinder { CylinderName = " Clamp " }];
        config.Tasks[0].DoSignals = [new BurnInDoSignal { DoName = "Lamp" }, new BurnInDoSignal { DoName = "Lamp" }];
        config.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor" }, new BurnInDiSignal { DiName = "Sensor" }];

        var result = _validator.Validate(config);

        Assert.Contains(result.Errors, error => error.TaskIndex == 0 && error.Message.Contains("轴「X」重复", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("气缸「Clamp」重复", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("DO「Lamp」重复", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("DI「Sensor」重复", StringComparison.Ordinal));
    }

    [Fact]
    public void Duplicate_names_compare_case_sensitively_after_trimming()
    {
        var config = Cycle(Axis("G", "X"));
        config.Tasks[0].Axes.Add(Axis("g", "X"));
        config.Tasks[0].Cylinders =
        [
            new BurnInCylinder { CylinderName = "C" },
            new BurnInCylinder { CylinderName = "c" },
        ];

        Assert.True(_validator.Validate(config).IsValid);
    }

    [Fact]
    public void An_axis_cannot_be_both_reciprocating_and_safe()
    {
        var config = Cycle(Axis("Gantry", "X"));
        config.Tasks[0].SafeAxes = [Axis("Gantry", "X")];

        var error = Assert.Single(_validator.Validate(config).Errors);

        Assert.Equal(0, error.TaskIndex);
        Assert.Contains("往复轴和安全轴", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Delay_must_stay_inside_zero_to_six_hundred_thousand_milliseconds()
    {
        var low = Cycle(Axis("G", "X"));
        low.Tasks[0].Cylinders = [new BurnInCylinder { CylinderName = "Clamp", DelayMs = -1 }];
        Assert.Contains(_validator.Validate(low).Errors, error => error.Message.Contains("600000", StringComparison.Ordinal));

        var high = Cycle(Axis("G", "X"));
        high.Tasks[0].DoSignals = [new BurnInDoSignal { DoName = "Lamp", DelayMs = BurnInConfigValidator.MaxDelayMs + 1 }];
        Assert.Contains(_validator.Validate(high).Errors, error => error.Message.Contains("延时", StringComparison.Ordinal));

        var edge = Cycle(Axis("G", "X"));
        edge.Tasks[0].Cylinders = [new BurnInCylinder { CylinderName = "Clamp", DelayMs = BurnInConfigValidator.MaxDelayMs }];
        Assert.True(_validator.Validate(edge).IsValid);
    }

    [Fact]
    public void Di_sample_time_and_toggle_count_are_bounded()
    {
        var low = Cycle(Axis("G", "X"));
        low.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", SampleSeconds = -1 }];
        Assert.Contains(_validator.Validate(low).Errors, error => error.Message.Contains("采样时间", StringComparison.Ordinal));

        var accepted = Cycle(Axis("G", "X"));
        accepted.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", SampleSeconds = 601 }];
        Assert.True(_validator.Validate(accepted).IsValid);

        var upper = Cycle(Axis("G", "X"));
        upper.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", SampleSeconds = BurnInConfigValidator.MaxSampleSeconds }];
        Assert.True(_validator.Validate(upper).IsValid);

        var high = Cycle(Axis("G", "X"));
        high.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", SampleSeconds = BurnInConfigValidator.MaxSampleSeconds + 1 }];
        Assert.Contains(_validator.Validate(high).Errors, error => error.Message.Contains("3600", StringComparison.Ordinal));

        var toggles = Cycle(Axis("G", "X"));
        toggles.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", MinToggleCount = -1 }];
        Assert.Contains(_validator.Validate(toggles).Errors, error => error.Message.Contains("翻转", StringComparison.Ordinal));

        var edge = Cycle(Axis("G", "X"));
        edge.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", SampleSeconds = 0, MinToggleCount = 0 }];
        Assert.True(_validator.Validate(edge).IsValid);
    }

    [Fact]
    public void Cycle_repeat_times_must_be_from_1_to_10_million()
    {
        var upper = Cycle(Axis("G", "X"));
        upper.RepeatTimes = BurnInConfigValidator.MaxRepeatTimes;
        Assert.True(_validator.Validate(upper).IsValid);

        var over = Cycle(Axis("G", "X"));
        over.RepeatTimes = BurnInConfigValidator.MaxRepeatTimes + 1;
        Assert.Contains(_validator.Validate(over).Errors, error => error.Message.Contains("10000000", StringComparison.Ordinal));
    }

    [Fact]
    public void A_blank_di_name_is_rejected()
    {
        var config = Cycle(Axis("G", "X"));
        config.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "  " }];

        var error = Assert.Single(_validator.Validate(config).Errors);

        Assert.Equal(0, error.TaskIndex);
        Assert.Equal("未选择 DI 信号", error.Message);
    }

    [Fact]
    public void Duplicate_axes_in_end_step_and_in_a_mutex_group_are_rejected()
    {
        var config = Cycle(Axis("G", "X"));
        config.EndStep = [Axis("Gantry", "Y"), Axis("Gantry", "Y")];
        config.MutexGroups =
        [
            new BurnInMutexGroup
            {
                GroupName = "Table",
                Axes = [Axis("Stage", "U"), Axis("Stage", "U")],
            },
        ];

        var result = _validator.Validate(config);

        Assert.Contains(result.Errors, error => error.TaskIndex is null && error.Message.Contains("收尾里的轴「Y」重复", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.TaskIndex is null && error.Message.Contains("互斥组「Table」里的轴「U」重复", StringComparison.Ordinal));
    }

    [Fact]
    public void Blank_cylinder_and_do_names_are_rejected()
    {
        var config = Cycle(Axis("G", "X"));
        config.Tasks[0].Cylinders = [new BurnInCylinder { CylinderName = "  " }];
        config.Tasks[0].DoSignals = [new BurnInDoSignal { DoName = "" }];

        var result = _validator.Validate(config);

        Assert.Contains(result.Errors, error => error.TaskIndex == 0 && error.Message.Contains("气缸名称不能为空", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("DO 名称不能为空", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Errors, error => error.Message.Contains("同一输出", StringComparison.Ordinal));
    }

    [Fact]
    public void Same_step_cylinder_and_do_with_the_same_output_are_rejected()
    {
        var config = new BurnInConfig
        {
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "空跑",
                    Cylinders = [new BurnInCylinder { CylinderName = "Lamp" }],
                    DoSignals = [new BurnInDoSignal { DoName = "Lamp" }],
                },
                new BurnInTask
                {
                    TaskName = "夹紧",
                    Cylinders = [new BurnInCylinder { CylinderName = " Clamp " }],
                    DoSignals = [new BurnInDoSignal { DoName = "clamp" }],
                },
            ],
        };

        var result = _validator.Validate(config);

        Assert.Equal(2, result.Errors.Count);
        Assert.Equal(0, result.Errors[0].TaskIndex);
        Assert.Equal("空跑", result.Errors[0].TaskName);
        Assert.Contains("同一输出", result.Errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(1, result.Errors[1].TaskIndex);
        Assert.Equal("夹紧", result.Errors[1].TaskName);
    }

    [Fact]
    public void Cylinder_and_do_in_different_steps_may_share_a_name()
    {
        var config = new BurnInConfig
        {
            Tasks =
            [
                new BurnInTask { TaskName = "甲", Cylinders = [new BurnInCylinder { CylinderName = "Clamp" }] },
                new BurnInTask { TaskName = "乙", DoSignals = [new BurnInDoSignal { DoName = "Clamp" }] },
            ],
        };

        Assert.True(_validator.Validate(config).IsValid);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Axis_index_outside_zero_to_five_is_rejected(int axisIndex)
    {
        var axis = Axis("G", "X");
        axis.AxisIndex = axisIndex;
        var result = _validator.Validate(Cycle(axis));

        var error = Assert.Single(result.Errors);
        Assert.Equal(0, error.TaskIndex);
        Assert.Contains("0 到 5", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void Expected_level_accepts_ignore_low_and_high(int level)
    {
        var config = Cycle(Axis("G", "X"));
        config.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", ExpectedLevel = level }];

        Assert.True(_validator.Validate(config).IsValid);
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    public void Expected_level_outside_the_spec_set_is_rejected(int level)
    {
        var config = Cycle(Axis("G", "X"));
        config.Tasks[0].DiSignals = [new BurnInDiSignal { DiName = "Sensor", ExpectedLevel = level }];

        Assert.Contains(_validator.Validate(config).Errors, error => error.TaskIndex == 0 && error.Message.Contains("期望电平", StringComparison.Ordinal));
    }

    [Fact]
    public void Null_config_throws()
    {
        Assert.Throws<ArgumentNullException>(() => _validator.Validate(null!));
    }

    private static BurnInConfig Cycle(BurnInAxis axis) =>
        new()
        {
            Tasks = [new BurnInTask { TaskName = "往复", Axes = [axis] }],
        };

    private static BurnInAxis Axis(string group, string name) =>
        new()
        {
            AxisGroup = group,
            AxisName = name,
            SpeedName = "WorkSpeed",
        };
}
