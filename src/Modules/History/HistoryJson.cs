using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgingTool.Modules.History;

/// <summary>
/// JSON options for history day files and accuracy files only.
/// The reference stores write enums in those files as text. BurnIn.json keeps numeric enums,
/// so the shared JsonOptions.Default converter list does not include this one.
/// </summary>
internal static class HistoryJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        // Fresh options, not a copy of JsonOptions.Default. That instance is already read-only
        // and its resolver would ignore a converter added afterwards. Flags match SPEC 6.4.
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
