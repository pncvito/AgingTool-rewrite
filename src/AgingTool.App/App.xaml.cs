using System.Windows;
using AgingTool.App.Composition;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.Views;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.App;

public partial class App : PrismApplication
{
    private readonly SingleInstanceGuard _singleInstance = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        // ARCH §2.6: single-instance mutex is the first startup check (AC-14.1).
        if (!_singleInstance.TryAcquire())
        {
            MessageBox.Show(
                SingleInstanceGuard.AlreadyRunningMessage,
                "AgingTool",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // ARCH 2.6: configure Serilog before the rest of startup.
        AppLog.Configure(AppContext.BaseDirectory);
        base.OnStartup(e);
    }

    /// <summary>
    /// Prism 8.1.97 calls CreateShell before InitializeModules, so this must not resolve
    /// module services such as IAuthService. The shell ViewModel is attached in OnInitialized.
    /// </summary>
    protected override Window CreateShell() => new MainWindow();

    protected override void InitializeShell(Window shell)
    {
        base.InitializeShell(shell);
        // AC-01.1: keep the main window hidden until login succeeds.
        shell.ShowInTaskbar = false;
        shell.Visibility = Visibility.Hidden;
    }

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        var orchestrator = new BackgroundServiceOrchestrator();
        containerRegistry.RegisterInstance(orchestrator);
        containerRegistry.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);
        AppShellRegistration.Register(containerRegistry);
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

        if (MainWindow is MainWindow shell)
        {
            shell.AttachViewModel(Container.Resolve<ViewModels.MainWindowViewModel>());
        }

        // Do not call base.OnInitialized(): Prism would Show() MainWindow before login.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Container.Resolve<ViewModels.MainWindowViewModel>().RefreshFromAuth();
        Container.Resolve<ISessionCoordinator>().Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (Container is not null)
            {
                Container.Resolve<ISessionCoordinator>().StopIdleLock();

                RunOrchestrator(static orchestrator => orchestrator.StopAsync());
            }

            base.OnExit(e);
        }
        finally
        {
            _singleInstance.Dispose();
            AppLog.Close();
        }
    }

    private void RunOrchestrator(Func<BackgroundServiceOrchestrator, Task> call)
    {
        var orchestrator = Container.Resolve<BackgroundServiceOrchestrator>();
        Task.Run(() => call(orchestrator)).GetAwaiter().GetResult();
    }
}
