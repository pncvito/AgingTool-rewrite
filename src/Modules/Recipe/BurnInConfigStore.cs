using System.IO;
using System.Text.Json;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Recipe;

/// <summary>
/// 读写 <c>Burnin/Config/BurnIn.json</c>。
/// 保存只覆盖界面字段，仅文件字段和未知属性留在磁盘上的值。
/// 无法解析时加载抛出 <see cref="InvalidDataException"/> 且不改文件。
/// 保存遇到无法解析的现有文件时，先把它复制为 <c>BurnIn.json.corrupt</c>（覆盖旧备份），再写入新内容。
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
            if (!File.Exists(_configPath))
            {
                return BurnInLoadResult.FileMissing();
            }

            try
            {
                return BurnInLoadResult.LoadedFromDisk(ReadOrThrow());
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return BurnInLoadResult.FileMissing();
            }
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
            if (IsConfigLocked(out var busy))
            {
                return OperationResult.Fail(busy);
            }

            var existing = ReadForMerge(out var corrupt);
            var toSave = existing is null ? config : Merge(existing, config);
            BurnInConfigShape.ReplaceNullStrings(toSave);

            var validation = _validator.Validate(toSave);
            if (!validation.IsValid)
            {
                return OperationResult.Fail(FormatValidation(validation));
            }

            if (corrupt)
            {
                File.Copy(_configPath, _configPath + CorruptFileSuffix, overwrite: true);
            }

            var json = BurnInJson.Serialize(toSave);
            await AtomicFile.WriteAllTextAsync(_configPath, json, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }
        finally
        {
            _gate.Release();
        }
    }

    private BurnInConfig ReadOrThrow()
    {
        var json = File.ReadAllText(_configPath);
        try
        {
            var config = BurnInJson.Deserialize(json) ?? throw new InvalidDataException("BurnIn.json 无法解析。");
            BurnInConfigShape.EnsureNoNullItems(config);
            BurnInConfigShape.ReplaceNullStrings(config);
            return config;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("BurnIn.json 无法解析。", ex);
        }
    }

    private BurnInConfig? ReadForMerge(out bool corrupt)
    {
        corrupt = false;
        if (!File.Exists(_configPath))
        {
            return null;
        }

        try
        {
            return ReadOrThrow();
        }
        catch (InvalidDataException)
        {
            corrupt = true;
            return null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static BurnInConfig Merge(BurnInConfig existing, BurnInConfig incoming)
    {
        existing.RepeatTimes = incoming.RepeatTimes;
        existing.Tasks = incoming.Tasks ?? [];
        existing.RunMode = incoming.RunMode;
        existing.DurationHours = incoming.DurationHours;
        existing.AccuracyTolerance = incoming.AccuracyTolerance;
        existing.AccuracySampleInterval = incoming.AccuracySampleInterval;
        return existing;
    }

    private bool IsConfigLocked(out string message)
    {
        AgingEngineState state;
        try
        {
            state = _readEngineState();
        }
        catch (NotImplementedException)
        {
            message = "";
            return false;
        }

        if (state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping)
        {
            message = BusyMessage(state);
            return true;
        }

        message = "";
        return false;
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
