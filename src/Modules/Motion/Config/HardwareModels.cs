using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Modules.Motion;

internal enum LeadshineCardKind
{
    Smc = 0,
    Dmc = 1,
}

internal sealed class HardwareSpeed
{
    public required string Name { get; init; }

    public double MoveVel { get; init; }

    public double MaxVel { get; init; }

    public double StartVel { get; init; }

    public double StopVel { get; init; }

    public double Acc { get; init; } = 0.1;

    public double Dec { get; init; } = 0.1;

    public SpeedProfile ToProfile() => new()
    {
        Name = Name,
        MoveVel = MoveVel,
        MaxVel = MaxVel > 0 ? MaxVel : MoveVel,
    };
}

internal sealed class HardwareAxis
{
    public required string Name { get; init; }

    public int Channel { get; init; }

    public AxisHomeKind HomeKind { get; init; }

    public int HomeOrder { get; init; }

    public int HomeMode { get; init; }

    public int HomeDirection { get; init; }

    public double HomeOffset { get; init; }

    public double HomeCoordinate { get; init; }

    public string HomeSpeedName { get; init; } = "";

    public int MotorType { get; init; }

    public bool IsAbsEncoder { get; init; }

    public double MaxVel { get; init; }

    public double Equiv { get; init; }

    public double OffsetPos { get; init; }

    public bool HasSlaveId { get; init; }

    public int SlaveId { get; init; }

    public int Address { get; init; }

    public int SubIndex { get; init; }

    public bool IsHasEncoder { get; init; }

    public double EncoderAndPositionGap { get; init; }

    public double TargetAndActPositionGap { get; init; }

    public int EncoderAndPositionStableDelayMs { get; init; }

    public AxisInfo ToInfo() => new()
    {
        Name = Name,
        Channel = Channel,
        HomeKind = HomeKind,
        HomeOrder = HomeOrder,
        HomeDirection = HomeDirection,
        HomeSpeedName = HomeSpeedName,
        HomePosition = HomeCoordinate,
        IsAbsEncoder = IsAbsEncoder || HomeKind == AxisHomeKind.AbsoluteEncoder,
        IsHasEncoder = IsHasEncoder,
    };
}

internal sealed class HardwareConfig
{
    public required string Directory { get; init; }

    public required string ControllerType { get; init; }

    public LeadshineCardKind CardKind { get; init; }

    public bool AutoOpen { get; init; } = true;

    public string Ip { get; init; } = "";

    public uint Baud { get; init; } = 115200;

    public ushort CardNo { get; init; }

    public int MaxAxis { get; init; } = 32;

    public int MaxDi { get; init; } = 64;

    public int MaxDo { get; init; } = 64;

    public double Equiv { get; init; } = 1;

    public string? EmcConfigPath { get; init; }

    public string MachineId { get; init; } = "";

    public string MachineName { get; init; } = "";

    public string MachineType { get; init; } = "";

    public bool IsDoorEnable { get; init; }

    public bool IsGratingEnable { get; init; }

    public bool HasMachineSetting { get; init; }

    public IReadOnlyList<HardwareAxis> Axes { get; init; } = [];

    public IReadOnlyList<HardwareSpeed> SpeedProfiles { get; init; } = [];

    public IReadOnlyList<SpeedProfile> Speeds => SpeedProfiles.Select(speed => speed.ToProfile()).ToArray();

    public IReadOnlyList<DiInfo> DigitalInputs { get; init; } = [];

    public IReadOnlyList<DoInfo> DigitalOutputs { get; init; } = [];

    public IReadOnlyList<CylinderInfo> Cylinders { get; init; } = [];

    public IReadOnlyList<AxisGroupInfo> AxisGroups { get; init; } = [];

    public HardwareSpeed? FindSpeed(string name) =>
        SpeedProfiles.FirstOrDefault(speed => string.Equals(speed.Name, name, StringComparison.Ordinal));

    public MotionConfigProjection ToProjection() => new()
    {
        AutoOpen = AutoOpen,
        Machine = new MachineInfo
        {
            MachineId = MachineId,
            Name = MachineName,
            Model = MachineType,
            ControllerType = ControllerType,
        },
        IsDoorEnable = IsDoorEnable,
        IsGratingEnable = IsGratingEnable,
        HasMachineSetting = HasMachineSetting,
        Axes = Axes.Select(axis => axis.ToInfo()).ToArray(),
        Speeds = Speeds,
        DigitalInputs = DigitalInputs,
        DigitalOutputs = DigitalOutputs,
        Cylinders = Cylinders,
        AxisGroups = AxisGroups,
    };
}

internal sealed class HardwareConfigLoad
{
    public HardwareConfig? Config { get; init; }

    public string? Error { get; init; }

    public bool Success => Config is not null && string.IsNullOrEmpty(Error);

    public static HardwareConfigLoad Ok(HardwareConfig config) => new() { Config = config };

    public static HardwareConfigLoad Fail(string error) => new() { Error = error };
}
