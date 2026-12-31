using System.IO;
using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf;

public class UiDispatchTests
{
    [Fact]
    public void BeginInvoke_runs_inline_when_no_dispatcher_is_available()
    {
        var ran = false;
        UiDispatch.BeginInvoke(() => ran = true);
        Assert.True(ran);
    }

    [Fact]
    public void Invoke_runs_inline_when_no_dispatcher_is_available()
    {
        var ran = false;
        UiDispatch.Invoke(() => ran = true);
        Assert.True(ran);
    }

    [Fact]
    public void BeginInvoke_and_Invoke_reject_a_null_action()
    {
        Assert.Throws<ArgumentNullException>(() => UiDispatch.BeginInvoke(null!));
        Assert.Throws<ArgumentNullException>(() => UiDispatch.Invoke(null!));
    }

    [Fact]
    public void Shared_helper_is_the_production_dispatch_path()
    {
        var root = RepoRoot();
        foreach (var file in Directory.GetFiles(Path.Combine(root, "src", "AgingTool.App", "ViewModels"), "*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("dispatcher.BeginInvoke", text, StringComparison.Ordinal);
            Assert.DoesNotContain("dispatcher.Invoke", text, StringComparison.Ordinal);
        }

        var helper = File.ReadAllText(Path.Combine(root, "src", "AgingTool.App", "Services", "UiDispatch.cs"));
        Assert.Contains("ArgumentNullException.ThrowIfNull(action)", helper, StringComparison.Ordinal);
        Assert.Contains("dispatcher.BeginInvoke(action)", helper, StringComparison.Ordinal);
        Assert.Contains("Dispatcher may already be shutting down.", helper, StringComparison.Ordinal);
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
