using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Tests.Unit;

public class BurnInConfigValidatorTests
{
    private readonly BurnInConfigValidator _validator = new();

    [Fact]
    public void Default_config_is_valid()
    {
        var result = _validator.Validate(new BurnInConfig());

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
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

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Errors.Count);
        Assert.Equal(0, result.Errors[0].TaskIndex);
        Assert.Equal("空跑", result.Errors[0].TaskName);
        Assert.Contains("步骤「空跑」", result.Errors[0].Message, StringComparison.Ordinal);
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

    [Fact]
    public void Blank_cylinder_and_do_names_are_not_the_same_output()
    {
        var config = new BurnInConfig
        {
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "未填",
                    Cylinders = [new BurnInCylinder { CylinderName = "  " }],
                    DoSignals = [new BurnInDoSignal { DoName = "" }],
                },
            ],
        };

        Assert.True(_validator.Validate(config).IsValid);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Axis_index_outside_zero_to_five_is_rejected(int axisIndex)
    {
        var config = new BurnInConfig
        {
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "往复",
                    Axes = [new BurnInAxis { AxisName = "X", AxisIndex = axisIndex }],
                    SafeAxes = [new BurnInAxis { AxisName = "Z", AxisIndex = 1 }],
                },
            ],
            EndStep = [new BurnInAxis { AxisName = "Y", AxisIndex = 5 }],
            MutexGroups =
            [
                new BurnInMutexGroup
                {
                    GroupName = "Table",
                    Axes = [new BurnInAxis { AxisName = "X", AxisIndex = 0 }],
                },
            ],
        };

        var result = _validator.Validate(config);

        var error = Assert.Single(result.Errors);
        Assert.Equal(0, error.TaskIndex);
        Assert.Equal("往复", error.TaskName);
        Assert.Contains("轴「X」", error.Message, StringComparison.Ordinal);
        Assert.Contains("0 到 5", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Safe_axis_end_step_and_mutex_axis_indexes_are_checked()
    {
        var config = new BurnInConfig
        {
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "往复",
                    SafeAxes = [new BurnInAxis { AxisName = "Z", AxisIndex = 6 }],
                },
            ],
            EndStep = [new BurnInAxis { AxisName = "Y", AxisIndex = -1 }],
            MutexGroups =
            [
                new BurnInMutexGroup
                {
                    GroupName = "Table",
                    Axes = [new BurnInAxis { AxisName = "X", AxisIndex = 8 }],
                },
            ],
        };

        var result = _validator.Validate(config);

        Assert.Equal(3, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.TaskIndex == 0 && error.Message.Contains("安全轴「Z」", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.TaskIndex is null && error.Message.Contains("收尾轴「Y」", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.TaskIndex is null && error.Message.Contains("互斥组「Table」", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void Expected_level_accepts_ignore_low_and_high(int level)
    {
        var config = TaskWithDi(level);

        Assert.True(_validator.Validate(config).IsValid);
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    public void Expected_level_outside_the_spec_set_is_rejected(int level)
    {
        var result = _validator.Validate(TaskWithDi(level));

        var error = Assert.Single(result.Errors);
        Assert.Equal(0, error.TaskIndex);
        Assert.Equal("采样", error.TaskName);
        Assert.Contains("期望电平", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Undefined_run_mode_and_load_status_are_rejected()
    {
        var config = new BurnInConfig
        {
            RunMode = (RunMode)9,
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "往复",
                    Axes = [new BurnInAxis { AxisName = "X", LoadStatus = (AxisLoadStatus)4 }],
                },
            ],
        };

        var result = _validator.Validate(config);

        Assert.Contains(result.Errors, error => error.TaskIndex is null && error.Message.Contains("运行模式", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.TaskIndex == 0 && error.Message.Contains("负载状态", StringComparison.Ordinal));
    }

    [Fact]
    public void Non_finite_numbers_are_rejected()
    {
        var config = new BurnInConfig
        {
            DurationHours = double.PositiveInfinity,
            AccuracyTolerance = double.NaN,
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "往复",
                    Axes = [new BurnInAxis { AxisName = "X", StartPos = double.NegativeInfinity }],
                    Cylinders = [new BurnInCylinder { CylinderName = "Clamp", DelayMs = double.NaN }],
                    DoSignals = [new BurnInDoSignal { DoName = "Lamp", DelayMs = double.NaN }],
                    DiSignals = [new BurnInDiSignal { DiName = "Sensor", SampleSeconds = double.NaN }],
                },
            ],
        };

        var result = _validator.Validate(config);

        Assert.Contains(result.Errors, error => error.Message.Contains("计划时长", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("定位容差", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("位置", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("气缸「Clamp」", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("DO「Lamp」", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Message.Contains("DI「Sensor」", StringComparison.Ordinal));
    }

    [Fact]
    public void Null_config_throws()
    {
        Assert.Throws<ArgumentNullException>(() => _validator.Validate(null!));
    }

    private static BurnInConfig TaskWithDi(int expectedLevel) =>
        new()
        {
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "采样",
                    DiSignals = [new BurnInDiSignal { DiName = "Sensor", ExpectedLevel = expectedLevel }],
                },
            ],
        };
}
