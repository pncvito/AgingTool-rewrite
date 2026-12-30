using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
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

        // 打开软件即在后台连接板卡；MC.json AutoOpen=false 时不自动连接。
        _ = Container.Resolve<HardwareConnectionService>().ConnectOnStartupAsync();

        if (MainWindow is MainWindow shell)
        {
            shell.AttachViewModel(Container.Resolve<ViewModels.MainWindowViewModel>());
        }

        // Do not call base.OnInitialized(): Prism would Show() MainWindow before login.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Container.Resolve<ViewModels.MainWindowViewModel>().RefreshFromAuth();
        Container.Resolve<ISessionCoordinator>().Start();
    }

    /// <summary>
    /// SPEC FR-14 / AC-14.3: cancel Windows shutdown or logoff while aging, board reset,
    /// homing, or travel search is in progress, and show the Chinese reason.
    /// The operator can still choose 仍要关机 in the system prompt.
    /// </summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        try
        {
            if (Container is not null)
            {
                var protection = Container.Resolve<IExitProtection>();
                if (protection.TryCancelSessionEnding())
                {
                    e.Cancel = true;
                    TrySetShutdownBlockReason(protection.LastSessionEndReason);
                    QueueSessionEndPrompt(protection);
                }
                else
                {
                    // A leftover reason makes later idle shutdowns wait on this app.
                    ReleaseShutdownBlockReason();
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("SessionEnding: " + ex);
        }

        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (Container is not null)
            {
                Container.Resolve<ISessionCoordinator>().StopIdleLock();

                var hardware = Container.Resolve<HardwareConnectionService>();
                hardware.PreventNewOperationsOnExit();
                Task.WhenAll(hardware.CancelAndWaitResetAsync(), hardware.CancelAndWaitConnectAsync())
                    .GetAwaiter()
                    .GetResult();
                Container.Resolve<ViewModels.BoardPanelViewModel>().Dispose();
                Container.Resolve<ViewModels.MainWindowViewModel>().Dispose();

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

    private IntPtr _shutdownBlockHwnd;
    private bool _sessionEndPromptPending;

    private void QueueSessionEndPrompt(IExitProtection protection)
    {
        if (_sessionEndPromptPending)
        {
            return;
        }

        _sessionEndPromptPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                protection.ShowSessionEndNotice();
            }
            finally
            {
                _sessionEndPromptPending = false;
            }
        });
    }

    private void TrySetShutdownBlockReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || Current is null)
        {
            return;
        }

        foreach (Window window in Current.Windows)
        {
            if (!window.IsVisible)
            {
                continue;
            }

            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                continue;
            }

            if (_shutdownBlockHwnd != IntPtr.Zero && _shutdownBlockHwnd != handle)
            {
                ReleaseShutdownBlockReason();
            }

            if (ShutdownBlockReasonCreate(handle, reason))
            {
                _shutdownBlockHwnd = handle;
            }

            return;
        }
    }

    private void ReleaseShutdownBlockReason()
    {
        if (_shutdownBlockHwnd == IntPtr.Zero)
        {
            return;
        }

        _ = ShutdownBlockReasonDestroy(_shutdownBlockHwnd);
        _shutdownBlockHwnd = IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShutdownBlockReasonCreate(IntPtr hWnd, string reason);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ShutdownBlockReasonDestroy(IntPtr hWnd);
}
