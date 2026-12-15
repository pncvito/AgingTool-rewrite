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

    [JsonPropertyName("Name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("IsDoorEnable")]
    public bool IsDoorEnable { get; set; }

    [JsonPropertyName("IsGratingEnable")]
    public bool IsGratingEnable { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>软行程文件中的一轴。Min 与 Max 必须同时存在。</summary>
public sealed class AxisTravelEntry
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("Min")]
    public double Min { get; set; }

    [JsonPropertyName("Max")]
    public double Max { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// <c>Data/AxisTravel.json</c>。读取时允许 <c>//</c> 注释。
/// 禁止空名和重复名。
/// </summary>
public sealed class AxisTravelDocument
{
    private List<AxisTravelEntry> _axes = [];

    [JsonPropertyName("Axes")]
    public List<AxisTravelEntry> Axes
    {
        get => _axes;
        set => _axes = value ?? [];
    }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

public enum AxisTravelLoadStatus
{
    /// <summary>文件存在且每轴都有名称、Min 和 Max，名称非空且不重复。</summary>
    Ok = 0,

    /// <summary>文件不存在。没有软行程记录，预检不因此失败。</summary>
    Missing = 1,

    /// <summary>无法解析，或出现空名、重复名、缺少 Min 或 Max。</summary>
    Corrupt = 2,

    /// <summary>没有读权限或其他 IO 失败。</summary>
    Unreadable = 3,
}

public sealed record AxisTravelLoadResult
{
    public AxisTravelLoadStatus Status { get; init; }

    public string Message { get; init; } = "";

    public AxisTravelDocument Document { get; init; } = new();

    public static AxisTravelLoadResult Ok(AxisTravelDocument document) =>
        new() { Status = AxisTravelLoadStatus.Ok, Document = document };

    public static AxisTravelLoadResult FileMissing() =>
        new() { Status = AxisTravelLoadStatus.Missing };

    public static AxisTravelLoadResult Corrupt(string message) =>
        new() { Status = AxisTravelLoadStatus.Corrupt, Message = message };

    public static AxisTravelLoadResult Unreadable(string message) =>
        new() { Status = AxisTravelLoadStatus.Unreadable, Message = message };
}
