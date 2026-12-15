using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using AgingTool.Verification.PrismSmoke.Module;
using Prism.Ioc;
using Prism.Modularity;
using Prism.Regions;

namespace AgingTool.Verification.PrismSmoke;

/// <summary>
/// Minimal Prism.DryIoc 8.1.97 startup check: load one IModule and navigate ContentRegion.
/// Run on Windows: dotnet run --project verification/PrismSmoke -- result.txt
/// </summary>
public partial class App : Prism.DryIoc.PrismApplication
{
    private string _resultPath;
    private DispatcherTimer? _timeout;
    private bool _finished;

    public App()
    {
        _resultPath = "prism-smoke-result.txt";
        DispatcherUnhandledException += (_, args) =>
        {
            Finish("FAIL " + args.Exception, 1);
            args.Handled = true;
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length > 0 && !string.IsNullOrWhiteSpace(e.Args[0]))
        {
            _resultPath = e.Args[0];
        }

        _timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timeout.Tick += (_, _) => Finish("FAIL timeout waiting for region navigation", 1);
        _timeout.Start();

        try
        {
            base.OnStartup(e);
        }
        catch (Exception ex)
        {
            Finish("FAIL startup " + ex, 1);
        }
    }

    protected override Window CreateShell() => Container.Resolve<ShellWindow>();

    protected override void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.Register<ShellWindow>();
        containerRegistry.RegisterForNavigation<SmokeView, SmokeViewModel>();
    }

    protected override void ConfigureModuleCatalog(IModuleCatalog moduleCatalog)
    {
        moduleCatalog.AddModule<SmokeModule>();
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (MainWindow is null)
        {
            Finish("FAIL shell window was not created", 1);
            return;
        }

        if (MainWindow.IsLoaded)
        {
            NavigateSmoke();
            return;
        }

        MainWindow.Loaded += (_, _) => NavigateSmoke();
    }

    private void NavigateSmoke()
    {
        try
        {
            var regionManager = Container.Resolve<IRegionManager>();
            if (!regionManager.Regions.ContainsRegionWithName("ContentRegion"))
            {
                Finish("FAIL ContentRegion was not created", 1);
                return;
            }

            regionManager.RequestNavigate("ContentRegion", nameof(SmokeView), OnNavigated);
        }
        catch (Exception ex)
        {
            Finish("FAIL navigate " + ex, 1);
        }
    }

    private void OnNavigated(NavigationResult result)
    {
        var regionManager = Container.Resolve<IRegionManager>();
        var viewActive = regionManager.Regions["ContentRegion"].ActiveViews.OfType<SmokeView>().Any();
        var passed = result.Result == true
            && result.Error is null
            && SmokeModule.Initialized
            && SmokeViewModel.NavigatedTo
            && viewActive;

        if (passed)
        {
            Finish("PASS module=True navigation=True region=ContentRegion view=SmokeView", 0);
            return;
        }

        Finish(
            "FAIL result=" + result.Result
            + " error=" + result.Error
            + " module=" + SmokeModule.Initialized
            + " navigated=" + SmokeViewModel.NavigatedTo
            + " viewActive=" + viewActive,
            1);
    }

    private void Finish(string line, int code)
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        if (_timeout is not null)
        {
            _timeout.Stop();
        }

        try
        {
            var fullPath = Path.GetFullPath(_resultPath);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, line + Environment.NewLine);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("result write failed: " + ex);
        }

        Console.WriteLine(line);
        Environment.ExitCode = code;
        Shutdown(code);
    }
}
