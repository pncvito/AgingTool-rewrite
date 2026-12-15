using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgingTool.Shared.Contracts.Motion;

/// <summary>
/// <c>Data/AxisTravel.json</c> 里一个轴名键下的值。Min 与 Max 必须同时存在。
/// 文件是以轴名为键的对象，不是数组。读取时允许 <c>//</c> 注释。
/// </summary>
public sealed class AxisTravel
{
    [JsonPropertyName("Min")]
    public double Min { get; set; }

    [JsonPropertyName("Max")]
    public double Max { get; set; }

    [JsonPropertyName("Source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; set; }

    [JsonPropertyName("UpdatedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? UpdatedAt { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
