using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.App.Views;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Auth;
using Prism.Events;
using Prism.Ioc;

namespace AgingTool.App.Composition;

/// <summary>Registers WPF shell adapters, views, and navigation targets.</summary>
public static class AppShellRegistration
{
    public static void Register(IContainerRegistry containerRegistry)
    {
        ArgumentNullException.ThrowIfNull(containerRegistry);

        containerRegistry.RegisterSingleton<IConfirmPresenter, WpfConfirmPresenter>();
        containerRegistry.RegisterSingleton<IRegionNavigator, PrismRegionNavigator>();
        AppServiceRegistration.Register(
            containerRegistry,
            UiDispatch.BeginInvoke);

        containerRegistry.Register<MainWindow>();
        containerRegistry.Register<LoginWindow>();

        containerRegistry.RegisterForNavigation<RunMonitorView, RunMonitorViewModel>(ViewNames.Monitor);
        containerRegistry.Register<RunMonitorViewModel>(provider =>
            new RunMonitorViewModel(
                provider.Resolve<AgingTool.Shared.Contracts.Aging.IAgingEngine>(),
                provider.Resolve<AgingTool.Shared.Contracts.Motion.IMotionAdapter>(),
                provider.Resolve<AgingTool.Shared.Contracts.Report.IBurnInReportService>(),
                provider.Resolve<AgingTool.Shared.Contracts.Auth.IAuthService>(),
                provider.Resolve<AgingTool.Shared.Contracts.Recipe.IBurnInConfigStore>(),
                provider.Resolve<IBurnInConfigDirtyState>(),
                provider.Resolve<Prism.Events.IEventAggregator>(),
                provider.Resolve<IDialogs>(),
                provider.Resolve<IToastService>(),
                new DispatcherCoordinateRefreshTimer(
                    AgingTool.Shared.Contracts.Motion.MotionLimits.MonitorCoordinateRefreshInterval)));
        containerRegistry.RegisterForNavigation<DebugView, DebugViewModel>(ViewNames.Debug);
        containerRegistry.Register<DebugViewModel>(provider =>
            new DebugViewModel(
                provider.Resolve<AgingTool.Shared.Contracts.Debug.IDebugService>(),
                provider.Resolve<AgingTool.Shared.Contracts.Motion.IMotionAdapter>(),
                provider.Resolve<AgingTool.Shared.Contracts.Auth.IAuthService>(),
                provider.Resolve<IDialogs>(),
                provider.Resolve<IToastService>(),
                new DispatcherCoordinateRefreshTimer(
                    AgingTool.Shared.Contracts.Motion.MotionLimits.DebugPollInterval)));
        containerRegistry.RegisterForNavigation<RecipeView, RecipeViewModel>(ViewNames.Recipe);
        containerRegistry.RegisterForNavigation<HistoryView, HistoryViewModel>(ViewNames.History);
        containerRegistry.RegisterForNavigation<OperationLogView, OperationLogViewModel>(ViewNames.OperationLog);
        containerRegistry.RegisterForNavigation<AccountManagementView, AccountManagementViewModel>(ViewNames.Accounts);
        containerRegistry.Register<AccountManagementViewModel>(provider =>
            new AccountManagementViewModel(
                provider.Resolve<IAuthService>(),
                provider.Resolve<IDialogs>(),
                provider.Resolve<IToastService>(),
                UiDispatch.BeginInvoke));
        containerRegistry.RegisterForNavigation<BoardPanelView, BoardPanelViewModel>(ViewNames.BoardPanel);
        containerRegistry.RegisterForNavigation<AlarmPanelView, AlarmPanelViewModel>(ViewNames.AlarmPanel);
        containerRegistry.Register<AlarmPanelViewModel>(provider =>
            new AlarmPanelViewModel(
                provider.Resolve<IAlarmService>(),
                provider.Resolve<IToastService>(),
                provider.Resolve<IEventAggregator>(),
                UiDispatch.BeginInvoke));
    }
}
