using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeBurnInConfigStore : IBurnInConfigStore
{
    public BurnInConfig Config { get; } = new();

    public BurnInLoadResult Load() => BurnInLoadResult.LoadedFromDisk(Config);

    public Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());
}
