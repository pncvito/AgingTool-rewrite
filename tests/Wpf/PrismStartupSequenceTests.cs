using System.IO;
using AgingTool.App;
using AgingTool.App.Composition;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Kernel;
using AgingTool.Tests.Integration;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Tests.Wpf;

public class PrismStartupSequenceTests
{
    [Fact]
    public void Prism_8_initialize_order_creates_shell_before_modules()
    {
        Assert.Equal(
            [
                PrismStartupOrder.RegisterTypes,
                PrismStartupOrder.ConfigureModuleCatalog,
                PrismStartupOrder.CreateShell,
                PrismStartupOrder.InitializeModules,
            ],
            PrismStartupOrder.InitializeSteps);

        var app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "App.xaml.cs"));
        Assert.Contains("protected override Window CreateShell() => new MainWindow();", app, StringComparison.Ordinal);
        Assert.DoesNotContain("Resolve<MainWindow>", app, StringComparison.Ordinal);
        Assert.Contains("AttachViewModel", app, StringComparison.Ordinal);

        var createShell = app.IndexOf("CreateShell()", StringComparison.Ordinal);
        var onInitialized = app.IndexOf("OnInitialized()", StringComparison.Ordinal);
        var attach = app.IndexOf("AttachViewModel", StringComparison.Ordinal);
        Assert.True(createShell >= 0 && onInitialized > createShell && attach > onInitialized);
    }

    [Fact]
    public void Real_prism_order_resolves_auth_only_after_initialize_modules()
    {
        var steps = new List<string>();
        var container = new DryIocPrismContainer();

        // RegisterTypes
        var orchestrator = new BackgroundServiceOrchestrator();
        container.RegisterInstance(orchestrator);
        container.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);
        container.RegisterInstance<IConfirmPresenter>(new RecordingConfirmPresenter());
        container.RegisterInstance<IRegionNavigator>(new FakeRegionNavigator());
        AppServiceRegistration.Register(container);
        steps.Add(PrismStartupOrder.RegisterTypes);

        Assert.False(container.IsRegistered(typeof(IAuthService)));
        Assert.ThrowsAny<Exception>(() => container.Resolve<IAuthService>());

        // A separate container proves the old CreateShell crash: resolving the shell VM
        // before modules fails because IAuthService is still missing. Do not resolve the
        // VM on the live container yet; DryIoc caches the failed singleton.
        var premature = CreateRegisteredContainer();
        Assert.ThrowsAny<Exception>(() => premature.Resolve<MainWindowViewModel>());

        // ConfigureModuleCatalog
        Assert.Equal(9, AppModuleCatalog.ModuleTypes.Count);
        steps.Add(PrismStartupOrder.ConfigureModuleCatalog);

        // CreateShell: must succeed without IAuthService.
        steps.Add(PrismStartupOrder.CreateShell);
        Assert.False(container.IsRegistered(typeof(IAuthService)));

        // InitializeModules: Prism calls RegisterTypes then OnInitialized per module, catalog order.
        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            var module = (IModule)container.Resolve(moduleType);
            module.RegisterTypes(container);
            module.OnInitialized(container);
        }

        steps.Add(PrismStartupOrder.InitializeModules);
        Assert.Equal(PrismStartupOrder.InitializeSteps, steps);

        var auth = container.Resolve<IAuthService>();
        Assert.NotNull(auth);
        var viewModel = container.Resolve<MainWindowViewModel>();
        Assert.NotNull(viewModel);
        Assert.Equal(RoleDisplay.SignedOut, viewModel.RoleText);
    }

    private static DryIocPrismContainer CreateRegisteredContainer()
    {
        var container = new DryIocPrismContainer();
        var orchestrator = new BackgroundServiceOrchestrator();
        container.RegisterInstance(orchestrator);
        container.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);
        container.RegisterInstance<IConfirmPresenter>(new RecordingConfirmPresenter());
        container.RegisterInstance<IRegionNavigator>(new FakeRegionNavigator());
        AppServiceRegistration.Register(container);
        return container;
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgingTool.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("找不到 AgingTool.slnx。");
    }
}
