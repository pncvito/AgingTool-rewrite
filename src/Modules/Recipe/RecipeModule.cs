using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Recipe;

public sealed class RecipeModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IBurnInConfigStore, BurnInConfigStore>();
        containerRegistry.RegisterSingleton<IBurnInConfigValidator, BurnInConfigValidator>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}

/// <summary>组合根占位。配方读写在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class BurnInConfigStore : IBurnInConfigStore
{
    public BurnInLoadResult Load() => throw Pending();

    public Task<OperationResult> SaveAsync(BurnInConfig config, CancellationToken cancellationToken = default) =>
        throw Pending();

    private static NotImplementedException Pending() => new("IBurnInConfigStore 的业务实现尚未接入。");
}

/// <summary>组合根占位。配方校验在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class BurnInConfigValidator : IBurnInConfigValidator
{
    public BurnInValidationResult Validate(BurnInConfig config) => throw Pending();

    private static NotImplementedException Pending() => new("IBurnInConfigValidator 的业务实现尚未接入。");
}
