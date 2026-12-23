using System.Text.Encodings.Web;
using System.Text.Json;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Motion;

/// <summary>
/// 读写 <c>Data/AxisTravel.json</c>。文件是以轴名为键的对象，每轴必须同时有有限的 Min 与 Max，且 Min 不大于 Max。
/// 读取跳过 <c>//</c> 与 <c>/* */</c> 注释，允许尾随逗号，属性名大小写不敏感。缺少文件时返回空字典，不创建文件。
/// 损坏或无法读取时抛出 <see cref="InvalidDataException"/> 或 IO 异常，不把损坏文件当成空行程。
/// 保存按轴更新或追加，不删除其他轴；写出缩进 JSON，注释不会保留。写入走 <see cref="AtomicFile"/>。
/// </summary>
public sealed class AxisTravelStore : IAxisTravelStore
{
    private static readonly JsonSerializerOptions WriteOptions = CreateWriteOptions();

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string _filePath;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public AxisTravelStore()
        : this(AppContext.BaseDirectory)
    {
    }

    internal AxisTravelStore(string programDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        _filePath = AppPaths.Combine(programDirectory, AppPaths.AxisTravelFile);
    }

    public IReadOnlyDictionary<string, AxisTravel> Load()
    {
        _gate.Wait();
        try
        {
            return LoadUnlocked();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SaveAxisAsync(
        string axisName,
        AxisTravel travel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(travel);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(axisName))
        {
            return OperationResult.Fail("轴名不能为空。");
        }

        if (!TryValidateTravel(travel, out var error))
        {
            return OperationResult.Fail(error);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var axes = LoadUnlocked();
            var key = FindExistingKey(axes, axisName) ?? axisName;
            axes[key] = Clone(travel);
            var json = JsonSerializer.Serialize(axes, WriteOptions);
            await AtomicFile.WriteAllTextAsync(_filePath, json, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }
        finally
        {
            _gate.Release();
        }
    }

    private Dictionary<string, AxisTravel> LoadUnlocked()
    {
        if (Directory.Exists(_filePath))
        {
            throw new IOException($"无法读取 {_filePath}。");
        }

        if (!File.Exists(_filePath))
        {
            return NewDictionary();
        }

        string json;
        try
        {
            json = File.ReadAllText(_filePath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return NewDictionary();
        }

        try
        {
            return Parse(json);
        }
        catch (JsonException ex)
        {
            throw Corrupt(ex);
        }
    }

    private static Dictionary<string, AxisTravel> Parse(string json)
    {
        using var document = JsonDocument.Parse(json, DocumentOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw Corrupt();
        }

        var axes = NewDictionary();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name))
            {
                throw new InvalidDataException("AxisTravel.json 含有空轴名。");
            }

            if (!seen.Add(property.Name))
            {
                throw new InvalidDataException($"AxisTravel.json 含有重复轴名：{property.Name}。");
            }

            axes[property.Name] = ReadAxis(property.Name, property.Value);
        }

        return axes;
    }

    private static AxisTravel ReadAxis(string axisName, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 必须是对象。");
        }

        double? min = null;
        double? max = null;
        string? source = null;
        DateTimeOffset? updatedAt = null;
        Dictionary<string, JsonElement>? extension = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var property in value.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 含有重复属性：{property.Name}。");
            }

            if (property.Name.Equals("Min", StringComparison.OrdinalIgnoreCase))
            {
                min = ReadFiniteNumber(axisName, "Min", property.Value);
            }
            else if (property.Name.Equals("Max", StringComparison.OrdinalIgnoreCase))
            {
                max = ReadFiniteNumber(axisName, "Max", property.Value);
            }
            else if (property.Name.Equals("Source", StringComparison.OrdinalIgnoreCase))
            {
                source = ReadOptionalString(axisName, "Source", property.Value);
            }
            else if (property.Name.Equals("UpdatedAt", StringComparison.OrdinalIgnoreCase))
            {
                updatedAt = ReadOptionalTimestamp(axisName, property.Value);
            }
            else
            {
                extension ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                extension[property.Name] = property.Value.Clone();
            }
        }

        if (min is null || max is null)
        {
            throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 必须同时有 Min 与 Max。");
        }

        if (min.Value > max.Value)
        {
            throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 的 Min 大于 Max。");
        }

        return new AxisTravel
        {
            Min = min.Value,
            Max = max.Value,
            Source = source,
            UpdatedAt = updatedAt,
            ExtensionData = extension,
        };
    }

    private static double ReadFiniteNumber(string axisName, string field, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number))
        {
            throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 的 {field} 必须是有限数字。");
        }

        return number;
    }

    private static string? ReadOptionalString(string axisName, string field, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 的 {field} 必须是字符串。");
        }

        return value.GetString();
    }

    private static DateTimeOffset? ReadOptionalTimestamp(string axisName, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String || !value.TryGetDateTimeOffset(out var timestamp))
        {
            throw new InvalidDataException($"AxisTravel.json 中轴 {axisName} 的 UpdatedAt 必须是时间。");
        }

        return timestamp;
    }

    private static bool TryValidateTravel(AxisTravel travel, out string error)
    {
        if (!double.IsFinite(travel.Min) || !double.IsFinite(travel.Max))
        {
            error = "Min 与 Max 必须是有限数字。";
            return false;
        }

        if (travel.Min > travel.Max)
        {
            error = "Min 不能大于 Max。";
            return false;
        }

        error = "";
        return true;
    }

    private static string? FindExistingKey(Dictionary<string, AxisTravel> axes, string axisName)
    {
        foreach (var key in axes.Keys)
        {
            if (key.Equals(axisName, StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        return null;
    }

    private static AxisTravel Clone(AxisTravel travel)
    {
        Dictionary<string, JsonElement>? extension = null;
        if (travel.ExtensionData is { Count: > 0 })
        {
            extension = new Dictionary<string, JsonElement>(travel.ExtensionData.Count, StringComparer.Ordinal);
            foreach (var pair in travel.ExtensionData)
            {
                extension[pair.Key] = pair.Value.Clone();
            }
        }

        return new AxisTravel
        {
            Min = travel.Min,
            Max = travel.Max,
            Source = travel.Source,
            UpdatedAt = travel.UpdatedAt,
            ExtensionData = extension,
        };
    }

    private static Dictionary<string, AxisTravel> NewDictionary() =>
        new(StringComparer.OrdinalIgnoreCase);

    private static InvalidDataException Corrupt(Exception? inner = null) =>
        inner is null
            ? new InvalidDataException("AxisTravel.json 无法解析。")
            : new InvalidDataException("AxisTravel.json 无法解析。", inner);

    private static JsonSerializerOptions CreateWriteOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
