using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Modules.Motion;

internal enum LeadshineCardKind
{
    Smc = 0,
    Dmc = 1,
}

internal sealed class HardwareAxis
{
    public required string Name { get; init; }

    public int Channel { get; init; }

    public AxisHomeKind HomeKind { get; init; }

    public int HomeOrder { get; init; }

    public ushort HomeDirection { get; init; }

    public ushort HomeMode { get; init; }

    public double Equiv { get; init; }

    public AxisInfo ToInfo() => new()
    {
        Name = Name,
        Channel = Channel,
        HomeKind = HomeKind,
        HomeOrder = HomeOrder,
    };
}

internal sealed class HardwareConfig
{
    public required string Directory { get; init; }

    public required string ControllerType { get; init; }

    public LeadshineCardKind CardKind { get; init; }

    public bool AutoOpen { get; init; } = true;

    public string Ip { get; init; } = "";

    public ushort CardNo { get; init; }

    public double Equiv { get; init; } = 1;

    public string MachineId { get; init; } = "";

    public string MachineName { get; init; } = "";

    public string MachineType { get; init; } = "";

    public bool IsDoorEnable { get; init; }

    public bool IsGratingEnable { get; init; }

    public IReadOnlyList<HardwareAxis> Axes { get; init; } = [];

    public IReadOnlyList<SpeedProfile> Speeds { get; init; } = [];

    public IReadOnlyList<DiInfo> DigitalInputs { get; init; } = [];

    public IReadOnlyList<DoInfo> DigitalOutputs { get; init; } = [];

    public IReadOnlyList<CylinderInfo> Cylinders { get; init; } = [];

    public IReadOnlyList<AxisGroupInfo> AxisGroups { get; init; } = [];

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
