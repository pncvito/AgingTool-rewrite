using System.Reflection;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class TestBoundaryTests
{
    [Fact]
    public void Production_source_does_not_reference_the_fake()
    {
        var src = Path.Combine(TestPaths.RepoRoot(), "src");
        var hits = new List<string>();
        foreach (var file in SourceFiles(src))
        {
            var text = File.ReadAllText(file);
            if (text.Contains("FakeMotionAdapter", StringComparison.Ordinal)
                || text.Contains("ProjectReference Include=\"..\\..\\tests", StringComparison.Ordinal)
                || text.Contains("ProjectReference Include=\"../../tests", StringComparison.Ordinal))
            {
                hits.Add(file);
            }
        }

        Assert.Empty(hits);
        Assert.Equal("AgingTool.Tests.Unit", typeof(FakeMotionAdapter).Assembly.GetName().Name);
    }

    [Fact]
    public void Projects_do_not_reference_CommunityToolkit_Mvvm()
    {
        var root = TestPaths.RepoRoot();
        var projects = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(root, "*.props", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path));
        foreach (var project in projects)
        {
            var text = File.ReadAllText(project);
            Assert.DoesNotContain("PackageReference Include=\"CommunityToolkit.Mvvm\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("PackageVersion Include=\"CommunityToolkit.Mvvm\"", text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(
            typeof(FakeMotionAdapter).Assembly.GetReferencedAssemblies(),
            reference => reference.Name == "CommunityToolkit.Mvvm");
    }

    [Fact]
    public void Production_assemblies_do_not_reference_the_test_double()
    {
        var assemblies = new[]
        {
            typeof(IMotionAdapter).Assembly,
            typeof(AppPaths).Assembly,
            typeof(IBackgroundService).Assembly,
        };
        foreach (var assembly in assemblies)
        {
            AssertNoTestReference(assembly);
        }

        foreach (var path in Directory.EnumerateFiles(AppContext.BaseDirectory, "AgingTool.Modules.*.dll"))
        {
            AssertNoTestReference(Assembly.LoadFrom(path));
        }
    }

    private static void AssertNoTestReference(Assembly assembly)
    {
        Assert.DoesNotContain(
            assembly.GetReferencedAssemblies(),
            reference => reference.Name is "CommunityToolkit.Mvvm"
                or "AgingTool.Tests.Unit"
                or "AgingTool.Tests.Integration"
                or "AgingTool.Tests.Wpf");
        Assert.DoesNotContain(assembly.GetTypes(), type => type.Name == "FakeMotionAdapter");
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
            {
                continue;
            }

            var extension = Path.GetExtension(file);
            if (extension is ".cs" or ".csproj" or ".xaml" or ".props")
            {
                yield return file;
            }
        }
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
}
