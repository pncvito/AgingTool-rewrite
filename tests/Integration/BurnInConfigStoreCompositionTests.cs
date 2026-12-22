using AgingTool.App;
using AgingTool.Modules.Aging;
using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Tests.Integration;

public class BurnInConfigStoreCompositionTests
{
    [Fact]
    public async Task Save_through_the_container_treats_the_placeholder_engine_as_not_aging()
    {
        var container = new DryIocPrismContainer();
        var orchestrator = new BackgroundServiceOrchestrator();
        container.RegisterInstance(orchestrator);
        container.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);
        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            var module = (IModule)container.Resolve(moduleType);
            module.RegisterTypes(container);
            module.OnInitialized(container);
        }

        Assert.IsType<AgingEngine>(container.Resolve<IAgingEngine>());
        var path = AppPaths.Combine(AppContext.BaseDirectory, AppPaths.BurnInConfigFile);
        try
        {
            var store = container.Resolve<IBurnInConfigStore>();
            var saved = await store.SaveAsync(new BurnInConfig
            {
                RepeatTimes = 2,
                Tasks =
                [
                    new BurnInTask
                    {
                        TaskName = "容器",
                        Axes = [new BurnInAxis { AxisGroup = "G", AxisName = "X", SpeedName = "WorkSpeed" }],
                    },
                ],
            });

            Assert.True(saved.Success, saved.Message);
            Assert.Equal(BurnInLoadStatus.Loaded, store.Load().Status);
            Assert.Equal(2, store.Load().Config.RepeatTimes);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            var corrupt = path + BurnInConfigStore.CorruptFileSuffix;
            if (File.Exists(corrupt))
            {
                File.Delete(corrupt);
            }
        }
    }
}
