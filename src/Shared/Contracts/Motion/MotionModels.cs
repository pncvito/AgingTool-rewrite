namespace AgingTool.Shared.Contracts.Motion;

public sealed record MachineInfo
{
    public string MachineId { get; init; } = "";

    public string Name { get; init; } = "";

    public string Model { get; init; } = "";

    /// <summary>控制卡 <c>$type</c>。</summary>
    public string ControllerType { get; init; } = "";
}

public sealed record AxisInfo
{
    public string Name { get; init; } = "";

    public int Channel { get; init; }

    public AxisHomeKind HomeKind { get; init; }

    /// <summary>1～4 为老化回零批次；0 不参与老化轴回零。</summary>
    public int HomeOrder { get; init; }

    /// <summary>回零方向。大于 0 时寻限位先找正限位；绝对值编码器轴仍先找负限位。</summary>
    public int HomeDirection { get; init; }

    /// <summary>回零速度档名。自动寻限位使用该档的运动速度。</summary>
    public string HomeSpeedName { get; init; } = "";

    /// <summary>回零完成后的坐标。离该位置近的一侧作为寻限位起点。</summary>
    public double HomePosition { get; init; }

    public bool IsAbsEncoder { get; init; }

    /// <summary>轴是否带编码器。精度抽检对带编码器的轴取编码器反馈，否则取指令位置。</summary>
    public bool IsHasEncoder { get; init; }
}

public sealed record SpeedProfile
{
    public string Name { get; init; } = "";

    public double MoveVel { get; init; }

    public double MaxVel { get; init; }
}

public sealed record DiInfo
{
    public string Name { get; init; } = "";

    public int Channel { get; init; }

    public DiFuncType Func { get; init; }

    /// <summary>低电平有效再叠加此取反后，<see cref="IoSample.Value"/> 为逻辑值。</summary>
    public bool ValueNegation { get; init; }
}

public sealed record DoInfo
{
    public string Name { get; init; } = "";

    public int Channel { get; init; }

    public bool ValueNegation { get; init; }
}

public sealed record CylinderInfo
{
    public string Name { get; init; } = "";

    public string? ExtendOutput { get; init; }

    public string? RetractOutput { get; init; }

    /// <summary>到位传感器。</summary>
    public string? ExtendInput { get; init; }

    /// <summary>原位传感器。</summary>
    public string? RetractInput { get; init; }
}

/// <summary>轴组。老化按组名加组内索引 0～5 引用，索引即 <see cref="Axes"/> 的位置。</summary>
public sealed record AxisGroupInfo
{
    public string Name { get; init; } = "";

    public IReadOnlyList<string> Axes { get; init; } = [];
}

/// <summary>已连接配置的只读投影。未连接时各列表为空。</summary>
public sealed record MotionConfigProjection
{
    public bool AutoOpen { get; init; }

    public MachineInfo Machine { get; init; } = new();

    public bool IsDoorEnable { get; init; }

    public bool IsGratingEnable { get; init; }

    /// <summary>硬件目录中是否读到了 MachineSetting.Json。缺失时屏蔽输出必须保持关闭。</summary>
    public bool HasMachineSetting { get; init; }

    public IReadOnlyList<AxisInfo> Axes { get; init; } = [];

    public IReadOnlyList<SpeedProfile> Speeds { get; init; } = [];

    public IReadOnlyList<DiInfo> DigitalInputs { get; init; } = [];

    public IReadOnlyList<DoInfo> DigitalOutputs { get; init; } = [];

    public IReadOnlyList<CylinderInfo> Cylinders { get; init; } = [];

    public IReadOnlyList<AxisGroupInfo> AxisGroups { get; init; } = [];
}

/// <summary>调试页轴状态。位置为指令位置，编码器为反馈位置。</summary>
public sealed record AxisStatus
{
    public string Name { get; init; } = "";

    public double CommandPosition { get; init; }

    public double EncoderPosition { get; init; }

    public bool PositiveLimit { get; init; }

    public bool NegativeLimit { get; init; }

    public bool Origin { get; init; }

    public bool Alarm { get; init; }

    public bool Moving { get; init; }

    public bool IsHomed { get; init; }

    public bool Enabled { get; init; }

    public string? Error { get; init; }
}

/// <summary>原位与到位。两者不是恰好一个为 true 时由上层报警。</summary>
public sealed record CylinderStatus
{
    public string Name { get; init; } = "";

    public bool? Retracted { get; init; }

    public bool? Extended { get; init; }

    public string? Error { get; init; }
}

public sealed record IoSample
{
    public string Name { get; init; } = "";

    public int Channel { get; init; }

    /// <summary>读失败时为 null。</summary>
    public bool? Value { get; init; }
}

/// <summary>一次未经去抖的安全采样。去抖由扫描方做，急停不需要去抖。</summary>
public sealed record SafetySample
{
    public bool ReadFailed { get; init; }

    public bool InputsComplete { get; init; }

    public string? BlockingReason { get; init; }

    public bool EmergencyStop { get; init; }

    public bool SafetyCircuitConfigured { get; init; }

    public bool SafetyCircuitOpen { get; init; }

    public bool Start { get; init; }

    public bool Stop { get; init; }

    public bool Reset { get; init; }

    /// <summary>未配置门输入时为 null。</summary>
    public bool? DoorOpen { get; init; }

    /// <summary>本次采样中打开的门名称。未开门或未配置时为空。</summary>
    public IReadOnlyList<string> OpenDoors { get; init; } = [];

    /// <summary>未配置光栅输入时为 null。</summary>
    public bool? GratingBlocked { get; init; }

    public bool DoorShield { get; init; }

    public bool GratingShield { get; init; }
}
