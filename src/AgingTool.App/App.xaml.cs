using System.Windows;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.App;

public partial class App : PrismApplication
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // ARCH 2.6: configure Serilog before the rest of startup.
        AppLog.Configure(AppContext.BaseDirectory);
        base.OnStartup(e);
    }

    protected override Window CreateShell() => new MainWindow();

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        var orchestrator = new BackgroundServiceOrchestrator();
        containerRegistry.RegisterInstance(orchestrator);
        containerRegistry.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);
    }

    protected override void ConfigureModuleCatalog(IModuleCatalog moduleCatalog)
    {
        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            moduleCatalog.AddModule(moduleType);
        }
    }

    protected override void OnInitialized()
    {
        RunOrchestrator(static orchestrator => orchestrator.StartAsync());
        base.OnInitialized();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (Container is not null)
            {
                RunOrchestrator(static orchestrator => orchestrator.StopAsync());
            }

            base.OnExit(e);
        }
        finally
        {
            AppLog.Close();
        }
    }

    private void RunOrchestrator(Func<BackgroundServiceOrchestrator, Task> call)
    {
        var orchestrator = Container.Resolve<BackgroundServiceOrchestrator>();
        Task.Run(() => call(orchestrator)).GetAwaiter().GetResult();
    }
}
