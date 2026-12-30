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
            action =>
            {
                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher is null || dispatcher.CheckAccess())
                {
                    action();
                    return;
                }

                dispatcher.BeginInvoke(action);
            });

        containerRegistry.Register<MainWindow>();
        containerRegistry.Register<LoginWindow>();

        containerRegistry.RegisterForNavigation<RunMonitorView, RunMonitorViewModel>(ViewNames.Monitor);
        containerRegistry.RegisterForNavigation<DebugView, DebugViewModel>(ViewNames.Debug);
        containerRegistry.RegisterForNavigation<RecipeView, RecipeViewModel>(ViewNames.Recipe);
        containerRegistry.RegisterForNavigation<HistoryView, HistoryViewModel>(ViewNames.History);
        containerRegistry.RegisterForNavigation<OperationLogView, OperationLogViewModel>(ViewNames.OperationLog);
        containerRegistry.RegisterForNavigation<AccountManagementView, AccountManagementViewModel>(ViewNames.Accounts);
        containerRegistry.Register<AccountManagementViewModel>(provider =>
            new AccountManagementViewModel(
                provider.Resolve<IAuthService>(),
                provider.Resolve<IDialogs>(),
                provider.Resolve<IToastService>(),
                AccountManagementViewModel.DispatchToUi));
        containerRegistry.RegisterForNavigation<BoardPanelView, BoardPanelViewModel>(ViewNames.BoardPanel);
        containerRegistry.RegisterForNavigation<AlarmPanelView, AlarmPanelViewModel>(ViewNames.AlarmPanel);
        containerRegistry.Register<AlarmPanelViewModel>(provider =>
            new AlarmPanelViewModel(
                provider.Resolve<IAlarmService>(),
                provider.Resolve<IToastService>(),
                provider.Resolve<IEventAggregator>(),
                AlarmPanelViewModel.DispatchToUi));
    }
}
