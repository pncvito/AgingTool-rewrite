using System.Text.Json;

namespace AgingTool.Shared.Infrastructure;

/// <summary>
/// Resolves the hardware config directory. The default is <see cref="DefaultDirectory"/>.
/// When <c>Data/hardware.json</c> exists but is unusable, <see cref="Error"/> is set and
/// <see cref="Directory"/> stays the default literal. Callers must honor <see cref="Error"/>
/// and must not open the default machine (SPEC 6.1, SPEC 10 item 2).
/// </summary>
public sealed record HardwareConfigLocation(string Directory, string? Error)
{
    public const string DefaultDirectory = @"D:\MotionConfig\ConfigHardware";

    public bool IsValid => string.IsNullOrEmpty(Error);

    public static HardwareConfigLocation Resolve(string programDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        var hardwarePath = AppPaths.Combine(programDirectory, AppPaths.HardwareFile);
        if (!File.Exists(hardwarePath))
        {
            return new HardwareConfigLocation(DefaultDirectory, null);
        }

        try
        {
            var json = File.ReadAllText(hardwarePath);
            if (!TryReadConfigDirectory(json, out var configured, out var readError))
            {
                return Invalid(readError);
            }

            var directory = IsAbsolutePath(configured)
                ? configured
                : AppPaths.Combine(programDirectory, configured);
            return new HardwareConfigLocation(directory, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Invalid($"Data/hardware.json 存在但无效：{ex.Message}，不使用缺省真机目录。");
        }
    }

    private static bool TryReadConfigDirectory(string json, out string configured, out string error)
    {
        configured = string.Empty;
        var documentOptions = new JsonDocumentOptions
        {
            CommentHandling = JsonOptions.Default.ReadCommentHandling,
            AllowTrailingCommas = JsonOptions.Default.AllowTrailingCommas,
        };
        using var document = JsonDocument.Parse(json, documentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            error = "Data/hardware.json 存在但无效：内容不是对象，不使用缺省真机目录。";
            return false;
        }

        string? value = null;
        var found = false;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!property.Name.Equals("ConfigDirectory", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (found)
            {
                error = "Data/hardware.json 存在但无效：ConfigDirectory 重复，不使用缺省真机目录。";
                return false;
            }

            found = true;
            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                value = null;
            }
            else if (property.Value.ValueKind != JsonValueKind.String)
            {
                error = "Data/hardware.json 存在但无效：ConfigDirectory 不是字符串，不使用缺省真机目录。";
                return false;
            }
            else
            {
                value = property.Value.GetString();
            }
        }

        if (!found || string.IsNullOrWhiteSpace(value))
        {
            error = "Data/hardware.json 存在但无效：缺少 ConfigDirectory，不使用缺省真机目录。";
            return false;
        }

        configured = value.Trim();
        error = string.Empty;
        return true;
    }

    internal static bool IsAbsolutePath(string path)
    {
        if (path.Length >= 3
            && char.IsAsciiLetter(path[0])
            && path[1] == ':'
            && (path[2] == '\\' || path[2] == '/'))
        {
            return true;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Path.IsPathRooted(path);
    }

    private static HardwareConfigLocation Invalid(string error) =>
        new(DefaultDirectory, error);
}
