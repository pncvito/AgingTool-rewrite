using System.Text.Json;
using AgingTool.Shared.Contracts.Report;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Report;

/// <summary>读写 <c>Data/settings.json</c>。缺文件或无法解析时线体工站为空。</summary>
internal sealed class ReportSettingsStore
{
    private readonly string _path;

    public ReportSettingsStore(string programDirectory)
    {
        _path = AppPaths.Combine(programDirectory, AppPaths.SettingsFile);
    }

    public string Load()
    {
        if (!File.Exists(_path))
        {
            return "";
        }

        try
        {
            var settings = JsonSerializer.Deserialize<ReportSettings>(File.ReadAllText(_path), JsonOptions.Default);
            return settings?.LineStation ?? "";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    public Task SaveAsync(string lineStation, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(new ReportSettings { LineStation = lineStation }, JsonOptions.Default);
        return AtomicFile.WriteAllTextAsync(_path, json, cancellationToken);
    }
}
