using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.App.Views;
using AgingTool.Shared.Contracts.Auth;
using Prism.Ioc;

namespace AgingTool.App.Composition;

/// <summary>Registers App-layer shell services, views, and navigation targets.</summary>
public static class AppShellRegistration
{
    public static void Register(IContainerRegistry containerRegistry)
    {
        ArgumentNullException.ThrowIfNull(containerRegistry);

        containerRegistry.RegisterSingleton<IConfirmPresenter, WpfConfirmPresenter>();
        containerRegistry.RegisterSingleton<IDialogs, AppDialogs>();
        containerRegistry.RegisterSingleton<IToastService, ToastService>();
        containerRegistry.RegisterSingleton<IRegionNavigator, PrismRegionNavigator>();
        containerRegistry.RegisterSingleton<IContentNavigator, ContentNavigator>();

        containerRegistry.RegisterSingleton<ToastHostViewModel>();
        containerRegistry.RegisterSingleton<BoardPanelViewModel>();
        containerRegistry.RegisterSingleton<AlarmPanelViewModel>();
        containerRegistry.RegisterSingleton<MainWindowViewModel>(provider =>
            new MainWindowViewModel(
                provider.Resolve<IAuthService>(),
                provider.Resolve<IContentNavigator>(),
                provider.Resolve<IDialogs>(),
                provider.Resolve<IToastService>(),
                provider.Resolve<ToastHostViewModel>(),
                action =>
                {
                    var dispatcher = System.Windows.Application.Current?.Dispatcher;
                    if (dispatcher is null || dispatcher.CheckAccess())
                    {
                        action();
                        return;
                    }

                    dispatcher.Invoke(action);
                }));

        containerRegistry.Register<MainWindow>();

        containerRegistry.RegisterForNavigation<MonitorView, MonitorViewModel>(ViewNames.Monitor);
        containerRegistry.RegisterForNavigation<DebugView, DebugViewModel>(ViewNames.Debug);
        containerRegistry.RegisterForNavigation<RecipeView, RecipeViewModel>(ViewNames.Recipe);
        containerRegistry.RegisterForNavigation<HistoryView, HistoryViewModel>(ViewNames.History);
        containerRegistry.RegisterForNavigation<AuditView, AuditViewModel>(ViewNames.Audit);
        containerRegistry.RegisterForNavigation<AccountsView, AccountsViewModel>(ViewNames.Accounts);
        containerRegistry.RegisterForNavigation<BoardPanelView, BoardPanelViewModel>(ViewNames.BoardPanel);
        containerRegistry.RegisterForNavigation<AlarmPanelView, AlarmPanelViewModel>(ViewNames.AlarmPanel);
    }
}
