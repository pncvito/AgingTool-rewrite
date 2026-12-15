using System.Windows;
using AgingTool.Shared.Kernel;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Modularity;
using Serilog;

namespace AgingTool.App;

public partial class App : PrismApplication
{
    protected override void OnStartup(StartupEventArgs e)
    {
        ConfigureSerilog();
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
        }
        finally
        {
            Log.CloseAndFlush();
            base.OnExit(e);
        }
    }

    /// <summary>
    /// Direct Serilog setup. Daily rolling files, retention, and source overrides belong to T5.
    /// </summary>
    private static void ConfigureSerilog()
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .CreateLogger();
    }

    private void RunOrchestrator(Func<BackgroundServiceOrchestrator, Task> call)
    {
        var orchestrator = Container.Resolve<BackgroundServiceOrchestrator>();
        Task.Run(() => call(orchestrator)).GetAwaiter().GetResult();
    }
}
