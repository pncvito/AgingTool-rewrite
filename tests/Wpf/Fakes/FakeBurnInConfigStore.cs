using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeBurnInConfigStore : IBurnInConfigStore
{
    public BurnInConfig Config { get; set; } = new();

    public BurnInLoadStatus Status { get; set; } = BurnInLoadStatus.Loaded;

    public string LoadMessage { get; set; } = "";

    public Exception? LoadException { get; set; }

    public OperationResult SaveResult { get; set; } = OperationResult.Ok();

    public BurnInConfig? LastSaved { get; private set; }

    public int LoadCalls { get; private set; }

    public int SaveCalls { get; private set; }

    public BurnInLoadResult Load()
    {
        LoadCalls++;
        if (LoadException is not null)
        {
            throw LoadException;
        }

        if (Status == BurnInLoadStatus.Missing)
        {
            return BurnInLoadResult.FileMissing();
        }

        return new BurnInLoadResult
        {
            Status = Status,
            Message = LoadMessage,
            Config = Config,
        };
    }

    public Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        LastSaved = config;
        if (!SaveResult.Success)
        {
            return Task.FromResult(SaveResult);
        }

        Config.RepeatTimes = config.RepeatTimes;
        Config.Tasks = config.Tasks ?? [];
        Config.RunMode = config.RunMode;
        Config.DurationHours = config.DurationHours;
        Config.AccuracyTolerance = config.AccuracyTolerance;
        Config.AccuracySampleInterval = config.AccuracySampleInterval;
        Status = BurnInLoadStatus.Loaded;
        return Task.FromResult(SaveResult);
    }
}
