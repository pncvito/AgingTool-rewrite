using System.Globalization;
using System.Text.Json;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Recipe;

/// <summary>
/// 读写 <c>Burnin/Config/BurnIn.json</c>。
/// 保存写出调用方给出的模型，包含仅文件字段和 <see cref="BurnInConfig.ExtensionData"/>。
/// 校验失败，或老化处于预检、运行、暂停、停止中时，不修改文件。
/// 无法解析时把原文件挪到同名 <c>.corrupt</c>，返回默认配置，不写回新文件。
/// </summary>
public sealed class BurnInConfigStore : IBurnInConfigStore
{
    public const string CorruptFileSuffix = ".corrupt";

    private readonly IBurnInConfigValidator _validator;

    private readonly Func<AgingEngineState> _readEngineState;

    private readonly string _configPath;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public BurnInConfigStore(
        IBurnInConfigValidator validator,
        Func<AgingEngineState> readEngineState,
        string programDirectory)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(readEngineState);
        _validator = validator;
        _readEngineState = readEngineState;
        _configPath = AppPaths.Combine(programDirectory, AppPaths.BurnInConfigFile);
    }

    public BurnInLoadResult Load()
    {
        _gate.Wait();
        try
        {
            return LoadCore();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var state = _readEngineState();
            if (BlocksSave(state))
            {
                return OperationResult.Fail(BusyMessage(state));
            }

            var validation = _validator.Validate(config);
            if (!validation.IsValid)
            {
                return OperationResult.Fail(FormatValidation(validation));
            }

            var json = BurnInJson.Serialize(config);
            await AtomicFile.WriteAllTextAsync(_configPath, json, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool BlocksSave(AgingEngineState state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;

    private BurnInLoadResult LoadCore()
    {
        if (!File.Exists(_configPath))
        {
            return BurnInLoadResult.FileMissing();
        }

        string json;
        try
        {
            json = File.ReadAllText(_configPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return BurnInLoadResult.FileMissing();
        }

        try
        {
            var config = BurnInJson.Deserialize(json);
            if (config is null)
            {
                MoveToCorrupt();
                return BurnInLoadResult.Corrupt(CorruptMessage(null));
            }

            return BurnInLoadResult.LoadedFromDisk(config);
        }
        catch (JsonException ex)
        {
            MoveToCorrupt();
            return BurnInLoadResult.Corrupt(CorruptMessage(ex));
        }
    }

    private void MoveToCorrupt()
    {
        var corruptPath = _configPath + CorruptFileSuffix;
        if (File.Exists(corruptPath))
        {
            File.Move(corruptPath, NextArchivePath(corruptPath));
        }

        File.Move(_configPath, corruptPath);
    }

    private static string NextArchivePath(string corruptPath)
    {
        var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        var directory = Path.GetDirectoryName(corruptPath) ?? "";
        var archived = Path.Combine(directory, "BurnIn.json." + stamp + CorruptFileSuffix);
        var suffix = 0;
        while (File.Exists(archived))
        {
            suffix++;
            var disambiguator = suffix.ToString(CultureInfo.InvariantCulture);
            archived = Path.Combine(directory, "BurnIn.json." + stamp + "-" + disambiguator + CorruptFileSuffix);
        }

        return archived;
    }

    private static string CorruptMessage(Exception? exception)
    {
        const string lead = "BurnIn.json 无法解析，已备份为 BurnIn.json.corrupt。";
        return exception is null || string.IsNullOrWhiteSpace(exception.Message)
            ? lead
            : lead + " " + exception.Message;
    }

    private static string BusyMessage(AgingEngineState state) => state switch
    {
        AgingEngineState.Prechecking => "老化预检中，不能保存配置。",
        AgingEngineState.Running => "老化运行中，不能保存配置。",
        AgingEngineState.Paused => "老化已暂停，不能保存配置。",
        AgingEngineState.Stopping => "老化停止中，不能保存配置。",
        _ => "老化进行中，不能保存配置。",
    };

    private static string FormatValidation(BurnInValidationResult validation)
    {
        if (validation.Errors.Count == 0)
        {
            return "老化配置校验未通过，未写入文件。";
        }

        return string.Join('\n', validation.Errors.Select(error => error.Message));
    }
}
