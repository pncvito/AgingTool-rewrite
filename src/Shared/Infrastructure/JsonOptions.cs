using System.Text.Json;

namespace AgingTool.Shared.Infrastructure;

/// <summary>
/// JSON options shared by file stores. SPEC 6.4 / ARCH 3.3: indented writing and
/// case-insensitive property names. Comments are skipped so AxisTravel files can contain them.
/// </summary>
public static class JsonOptions
{
    public static JsonSerializerOptions Default { get; } = CreateDefault();

    private static JsonSerializerOptions CreateDefault()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
