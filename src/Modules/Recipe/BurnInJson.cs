using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Recipe;

/// <summary>
/// <c>BurnIn.json</c> 的读写选项。在共享 <see cref="JsonOptions.Default"/> 上保持缩进、
/// 大小写不敏感和注释跳过，并让枚举继续写成 JSON 数字（不用 <see cref="JsonStringEnumConverter"/>）。
/// 中文按 UTF-8 原样写出，样例文件才能往返不变。
/// </summary>
internal static class BurnInJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    public static string Serialize(BurnInConfig config) =>
        JsonSerializer.Serialize(config, Options);

    public static BurnInConfig? Deserialize(string json) =>
        JsonSerializer.Deserialize<BurnInConfig>(json, Options);

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonOptions.Default)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true,
            NewLine = "\n",
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
