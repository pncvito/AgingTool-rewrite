using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using Prism.Ioc;

namespace AgingTool.App.Composition;

/// <summary>
/// App-layer services and shell ViewModels. These registrations must not resolve
/// module services such as <see cref="IAuthService"/>; Prism creates the shell
/// before <c>InitializeModules</c>.
/// </summary>
public static class AppServiceRegistration
{
    public static void Register(IContainerRegistry containerRegistry) =>
        Register(containerRegistry, dispatch: null);

    public static void Register(IContainerRegistry containerRegistry, Action<Action>? dispatch)
    {
        ArgumentNullException.ThrowIfNull(containerRegistry);

        containerRegistry.RegisterSingleton<IDialogs, AppDialogs>();
        containerRegistry.RegisterSingleton<IToastService, ToastService>();
        containerRegistry.RegisterSingleton<IFileSaveDialog, WpfFileSaveDialog>();
        containerRegistry.RegisterSingleton<IBurnInConfigDirtyState, BurnInConfigDirtyState>();
        containerRegistry.Register<ICoordinateRefreshTimer>(() =>
            new DispatcherCoordinateRefreshTimer(AgingTool.Shared.Contracts.Motion.MotionLimits.DebugPollInterval));
        containerRegistry.RegisterSingleton<IContentNavigator, ContentNavigator>();
        containerRegistry.RegisterSingleton<ToastHostViewModel>();
        containerRegistry.RegisterSingleton<HardwareConnectionService>(provider =>
            new HardwareConnectionService(
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IAgingEngine>(),
                provider.Resolve<IDebugService>(),
                provider.Resolve<IBoardOperationGate>(),
                provider.Resolve<IOperationLog>()));
        containerRegistry.RegisterSingleton<BoardPanelViewModel>(provider =>
            new BoardPanelViewModel(
                provider.Resolve<HardwareConnectionService>(),
                provider.Resolve<IAgingEngine>(),
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IToastService>(),
                UiDispatch.BeginInvoke));
        containerRegistry.RegisterSingleton<IIdleTimeSource, Win32IdleTimeSource>();
        containerRegistry.RegisterSingleton<IVisibleDialogProbe, WpfVisibleDialogProbe>();
        containerRegistry.RegisterSingleton<IShellWindows, WpfShellWindows>();
        containerRegistry.RegisterSingleton<IMachineBusyProbe>(provider =>
            new MachineBusyProbe(
                provider.Resolve<IAgingEngine>(),
                provider.Resolve<IMotionAdapter>(),
                provider.Resolve<IDebugService>(),
                provider.Resolve<IBoardOperationGate>(),
                provider.Resolve<HardwareConnectionService>()));
        containerRegistry.RegisterSingleton<IExitProtection>(provider =>
            new ExitProtection(
                provider.Resolve<IAgingEngine>(),
                provider.Resolve<IMachineBusyProbe>(),
                provider.Resolve<IDialogs>(),
                provider.Resolve<IOperationLog>(),
                provider.Resolve<IAuthService>(),
                debug: provider.Resolve<IDebugService>(),
                motion: provider.Resolve<IMotionAdapter>(),
                hardware: provider.Resolve<HardwareConnectionService>()));
        containerRegistry.RegisterSingleton<ISessionCoordinator>(provider =>
            CreateSessionCoordinator(provider, dispatch));
        containerRegistry.Register<LoginWindowViewModel>(provider =>
            new LoginWindowViewModel(provider.Resolve<IAuthService>()));
        containerRegistry.RegisterSingleton<MainWindowViewModel>(provider =>
            CreateMainWindowViewModel(provider, dispatch));
    }

    public static SessionCoordinator CreateSessionCoordinator(IContainerProvider provider, Action<Action>? dispatch)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return new SessionCoordinator(
            provider.Resolve<IAuthService>(),
            provider.Resolve<IContentNavigator>(),
            provider.Resolve<IRegionNavigator>(),
            provider.Resolve<IDialogs>(),
            provider.Resolve<IShellWindows>(),
            provider.Resolve<IIdleTimeSource>(),
            provider.Resolve<IVisibleDialogProbe>(),
            provider.Resolve<IExitProtection>(),
            dispatch: dispatch);
    }

    public static MainWindowViewModel CreateMainWindowViewModel(IContainerProvider provider) =>
        CreateMainWindowViewModel(provider, dispatch: null);

    public static MainWindowViewModel CreateMainWindowViewModel(IContainerProvider provider, Action<Action>? dispatch)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return new MainWindowViewModel(
            provider.Resolve<IAuthService>(),
            provider.Resolve<IContentNavigator>(),
            provider.Resolve<IDialogs>(),
            provider.Resolve<IToastService>(),
            provider.Resolve<ToastHostViewModel>(),
            dispatch,
            provider.Resolve<ISessionCoordinator>(),
            provider.Resolve<HardwareConnectionService>());
    }
}
