using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using AgingTool.App;
using AgingTool.Modules.Aging;
using AgingTool.Modules.Alarm;
using AgingTool.Modules.Audit;
using AgingTool.Modules.Auth;
using AgingTool.Modules.Debug;
using AgingTool.Modules.History;
using AgingTool.Modules.Motion;
using AgingTool.Modules.Recipe;
using AgingTool.Modules.Report;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Contracts.Report;
using AgingTool.Shared.Kernel;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Tests.Integration;

public class ModuleCompositionTests
{
    private static readonly (Type Service, Type Implementation)[] KeyServices =
    [
        (typeof(IAxisTravelStore), typeof(AxisTravelStore)),
        (typeof(IBurnInConfigStore), typeof(BurnInConfigStore)),
        (typeof(IBurnInConfigValidator), typeof(BurnInConfigValidator)),
        (typeof(IAlarmService), typeof(AlarmService)),
        (typeof(IAuthService), typeof(AuthService)),
        (typeof(IOperationLog), typeof(OperationLog)),
        (typeof(IHistoryService), typeof(HistoryService)),
        (typeof(IBurnInReportService), typeof(BurnInReportService)),
        (typeof(IAgingEngine), typeof(AgingEngine)),
        (typeof(IDebugService), typeof(DebugService)),
    ];

    [Fact]
    public void Module_catalog_order_is_fixed()
    {
        Assert.Equal(
            [
                nameof(MotionModule),
                nameof(RecipeModule),
                nameof(AlarmModule),
                nameof(AuthModule),
                nameof(AuditModule),
                nameof(HistoryModule),
                nameof(ReportModule),
                nameof(AgingModule),
                nameof(DebugModule),
            ],
            AppModuleCatalog.ModuleTypes.Select(type => type.Name));

        var catalog = new ModuleCatalogBase();
        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            catalog.AddModule(new CodeModuleInfo(moduleType));
        }

        catalog.Initialize();

        Assert.IsType<ModuleCatalogBase>(catalog);
        Assert.Equal(
            AppModuleCatalog.ModuleTypes.Select(type => type.AssemblyQualifiedName),
            catalog.Modules.Select(module => module.ModuleType));
        Assert.All(catalog.Modules, module => Assert.Equal("", module.Ref));
    }

    [Fact]
    public async Task DryIoc_loads_modules_and_resolves_key_services()
    {
        var container = new DryIocPrismContainer();
        var orchestrator = new BackgroundServiceOrchestrator();
        container.RegisterInstance(orchestrator);
        container.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);

        var initialized = new List<string>();
        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            var module = (IModule)container.Resolve(moduleType);
            module.RegisterTypes(container);
            module.OnInitialized(container);
            initialized.Add(moduleType.Name);
        }

        Assert.Equal(AppModuleCatalog.ModuleTypes.Select(type => type.Name), initialized);
        Assert.Same(orchestrator, container.Resolve<BackgroundServiceOrchestrator>());
        Assert.Same(orchestrator, container.Resolve<IBackgroundServiceRegistry>());

        foreach (var (service, implementation) in KeyServices)
        {
            var first = container.Resolve(service);
            var second = container.Resolve(service);
            Assert.IsType(implementation, first);
            Assert.Same(first, second);
        }

        var motion = container.Resolve<IMotionAdapter>();
        Assert.Same(motion, container.Resolve<IMotionAdapter>());
        Assert.True(
            motion is LeadshineMotionAdapter or UnavailableMotionAdapter,
            motion.GetType().FullName);
        if (!OperatingSystem.IsWindows())
        {
            Assert.IsType<UnavailableMotionAdapter>(motion);
        }

        Assert.Equal(
            [typeof(AuditWriteQueue), typeof(AuditGlue), typeof(HistoryRecorder), typeof(SafetyMonitor)],
            orchestrator.Services.Select(service => service.GetType()));

        await orchestrator.StartAsync();
        await orchestrator.StopAsync();
    }

    [Fact]
    public void Production_code_does_not_use_a_directory_catalog_or_generic_host()
    {
        var root = FindRepositoryRoot();
        var forbidden = new[]
        {
            "DirectoryModuleCatalog",
            "IServiceCollection",
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.DependencyInjection",
            "Serilog.Extensions.Hosting",
            "CommunityToolkit.Mvvm",
        };

        var hits = new List<string>();
        foreach (var file in EnumerateProductFiles(root))
        {
            var text = StripComments(file, File.ReadAllText(file));
            foreach (var token in forbidden)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    hits.Add(Path.GetRelativePath(root, file) + ": " + token);
                }
            }
        }

        var packages = File.ReadAllText(Path.Combine(root, "Directory.Packages.props"));
        foreach (var packageId in new[]
                 {
                     "Microsoft.Extensions.Hosting",
                     "Microsoft.Extensions.DependencyInjection",
                     "CommunityToolkit.Mvvm",
                     "Serilog.Extensions.Hosting",
                 })
        {
            if (packages.Contains($"Include=\"{packageId}\"", StringComparison.Ordinal))
            {
                hits.Add("Directory.Packages.props: " + packageId);
            }
        }

        Assert.Empty(hits);

        var app = File.ReadAllText(Path.Combine(root, "src", "AgingTool.App", "App.xaml.cs"));
        Assert.Contains("AppModuleCatalog.ModuleTypes", app, StringComparison.Ordinal);
        Assert.Contains("AddModule", app, StringComparison.Ordinal);
        Assert.Contains("AppLog.Configure", app, StringComparison.Ordinal);
        Assert.Contains("AppLog.Close", app, StringComparison.Ordinal);
        Assert.Contains("StartAsync", app, StringComparison.Ordinal);
        Assert.Contains("StopAsync", app, StringComparison.Ordinal);

        var xaml = File.ReadAllText(Path.Combine(root, "src", "AgingTool.App", "App.xaml"));
        Assert.DoesNotContain("StartupUri", xaml, StringComparison.Ordinal);

        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            Assert.DoesNotContain(
                moduleType.Assembly.GetReferencedAssemblies(),
                reference => reference.Name is "Microsoft.Extensions.Hosting"
                    or "Microsoft.Extensions.DependencyInjection"
                    or "CommunityToolkit.Mvvm"
                    or "Serilog.Extensions.Hosting");
        }
    }

    private static string StripComments(string path, string text)
    {
        if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            var withoutBlocks = BlockComment.Replace(text, "");
            var builder = new StringBuilder();
            foreach (var line in withoutBlocks.Split('\n'))
            {
                var index = line.IndexOf("//", StringComparison.Ordinal);
                builder.AppendLine(index >= 0 ? line[..index] : line);
            }

            return builder.ToString();
        }

        return XmlComment.Replace(text, "");
    }

    private static readonly Regex BlockComment = new(@"/\*.*?\*/", RegexOptions.Singleline);

    private static readonly Regex XmlComment = new("<!--.*?-->", RegexOptions.Singleline);

    private static IEnumerable<string> EnumerateProductFiles(string root)
    {
        var source = Path.Combine(root, "src");
        foreach (var file in Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }
    }

    private static string FindRepositoryRoot()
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

    private sealed class CodeModuleInfo : IModuleInfo
    {
        public CodeModuleInfo(Type moduleType)
        {
            ModuleName = moduleType.Name;
            ModuleType = moduleType.AssemblyQualifiedName
                ?? throw new InvalidOperationException(moduleType.Name + " 没有程序集限定名。");
            DependsOn = [];
            InitializationMode = InitializationMode.WhenAvailable;
            State = ModuleState.NotStarted;
            Ref = "";
        }

        public Collection<string> DependsOn { get; set; }

        public InitializationMode InitializationMode { get; set; }

        public string ModuleName { get; set; }

        public string ModuleType { get; set; }

        public string Ref { get; set; }

        public ModuleState State { get; set; }
    }
}
