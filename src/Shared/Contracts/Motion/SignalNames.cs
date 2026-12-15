namespace AgingTool.Shared.Contracts.Motion;

public static class SafetyInputNames
{
    public const string SafetyCircuitStatus = "SafetyCircuitStatus";
}

/// <summary>屏蔽输出名，与 SPEC §6.2 的 <c>ShieldOutputs</c> 一致。</summary>
public static class ShieldOutputs
{
    public const string SafetyDoorShielding = "SafetyDoorShielding";

    public const string GratingShielding = "GratingShielding";
}

public static class TowerLightOutputs
{
    public const string TriColorGreenLight = "TriColorGreenLight";

    public const string TriColorYellowLight = "TriColorYellowLight";

    public const string TriColorRedLight = "TriColorRedLight";

    public const string Buzzer = "Buzzer";
}

public static class HardwareDefaults
{
    public const string ConfigDirectory = @"D:\MotionConfig\ConfigHardware";

    public const string EmcConfigFileName = "脉冲当量配置.ini";
}
