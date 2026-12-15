using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgingTool.Shared.Contracts.Motion;

/// <summary><c>Data/hardware.json</c>。无效时不得改用缺省目录真连，以解析错误为准。</summary>
public sealed class HardwareSettings
{
    [JsonPropertyName("ConfigDirectory")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConfigDirectory { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// <c>MC.json</c> 中 SPEC 点名的字段。其余键留在 <see cref="ExtensionData"/>。
/// <see cref="AutoOpen"/> 缺省为 true：只有显式 false 才不在启动后连接。
/// </summary>
public sealed class MotionCardFile
{
    [JsonPropertyName("$type")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    [JsonPropertyName("AutoOpen")]
    public bool AutoOpen { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary><c>MachineSetting.Json</c> 中 SPEC §6.2 点名的字段。</summary>
public sealed class MachineSettingFile
{
    [JsonPropertyName("MachineId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MachineId { get; set; }

    [JsonPropertyName("MachineName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MachineName { get; set; }

    [JsonPropertyName("IsDoorEnable")]
    public bool IsDoorEnable { get; set; }

    [JsonPropertyName("IsGratingEnable")]
    public bool IsGratingEnable { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

