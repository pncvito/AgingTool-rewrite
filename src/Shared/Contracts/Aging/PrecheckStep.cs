namespace AgingTool.Shared.Contracts.Aging;

/// <summary>非试运行预检顺序，与 SPEC FR-16 一致。数值即步骤序号，从 0 起。</summary>
public enum PrecheckStep
{
    Connect = 0,
    SafetyInputsConfigured = 1,
    SafetySignalsReadable = 2,
    ShieldOutputs = 3,
    HardwareReferences = 4,
    SoftTravel = 5,
    AxesIdle = 6,
    AxesHomed = 7,
    ClearAlarmAndEnable = 8,
    ResetCylinders = 9,
}

public static class PrecheckRules
{
    /// <summary>
    /// 试运行跳过安全输入完整性、屏蔽输出、清报警使能和气缸复位。
    /// 试运行的连接步不主动开卡，未连接则失败。
    /// </summary>
    public static bool IsSkippedInDryRun(PrecheckStep step) =>
        step is PrecheckStep.SafetyInputsConfigured
            or PrecheckStep.ShieldOutputs
            or PrecheckStep.ClearAlarmAndEnable
            or PrecheckStep.ResetCylinders;
}
