using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Recipe;

public sealed class RecipeModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IBurnInConfigValidator, BurnInConfigValidator>();
        // 保存时才读引擎状态。占位实现抛出 NotImplementedException 时，存储视为当前没有在老化。
        // Recipe 先于 Aging 初始化，而且引擎实现会依赖本存储，不能在构造函数里互解析。
        containerRegistry.RegisterSingleton(
            typeof(IBurnInConfigStore),
            static provider => new BurnInConfigStore(
                provider.Resolve<IBurnInConfigValidator>(),
                () => provider.Resolve<IAgingEngine>().State,
                AppContext.BaseDirectory));
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}
