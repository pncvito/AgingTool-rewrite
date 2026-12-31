using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Debug;

namespace AgingTool.Tests.Wpf;

public class RecipeViewTests
{
    [Fact]
    public void View_xaml_has_recipe_editing_seek_limit_and_read_only_banner()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Views", "RecipeView.xaml"));
        Assert.Contains("prism:ViewModelLocator.AutoWireViewModel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"保存\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"加载\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"添加步骤\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"全部轴寻限位\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"停止寻限位\"", xaml, StringComparison.Ordinal);
        Assert.Contains("循环次数", xaml, StringComparison.Ordinal);
        Assert.Contains("定位容差", xaml, StringComparison.Ordinal);
        Assert.Contains("抽检间隔", xaml, StringComparison.Ordinal);
        Assert.Contains("寻限位安全距离", xaml, StringComparison.Ordinal);
        Assert.Contains("最大寻找行程", xaml, StringComparison.Ordinal);
        Assert.Contains("往复轴", xaml, StringComparison.Ordinal);
        Assert.Contains("安全轴", xaml, StringComparison.Ordinal);
        Assert.Contains("添加气缸", xaml, StringComparison.Ordinal);
        Assert.Contains("添加 DO", xaml, StringComparison.Ordinal);
        Assert.Contains("添加 DI", xaml, StringComparison.Ordinal);
        Assert.Contains("老化进行中，配置页只读。", xaml, StringComparison.Ordinal);
        Assert.Contains("有未保存的修改。", xaml, StringComparison.Ordinal);
        Assert.Contains("BasedOn=\"{StaticResource MahApps.Styles.DataGridRow}\"", xaml, StringComparison.Ordinal);
        Assert.Equal(5, xaml.Split("CanUserDeleteRows=\"False\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("Header=\"负载\"", xaml, StringComparison.Ordinal);
        Assert.Contains("IsEditingLocked", xaml, StringComparison.Ordinal);
        Assert.Equal(2, xaml.Split("SelectedValue=\"{Binding LoadStatus, UpdateSourceTrigger=PropertyChanged}\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("IsEnabled=\"{Binding DataContext.CanEditControls, RelativeSource={RelativeSource AncestorType=UserControl}}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("_motion.MoveAbsoluteAsync", File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "RecipeViewModel.cs")), StringComparison.Ordinal);
        Assert.DoesNotContain("IsReadOnly=\"{Binding IsReadOnly}\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("暂停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("急停", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("#0B63CE", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsyncDelegateCommand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("老化配置页将在后续任务实现。", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("{Binding Detail}", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_model_uses_prism_navigation_dirty_state_and_begin_invoke()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "RecipeViewModel.cs"));
        Assert.Contains("BindableBase", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand", source, StringComparison.Ordinal);
        Assert.Contains("DelegateCommand<RecipeStepViewModel>", source, StringComparison.Ordinal);
        Assert.Contains("INavigationAware", source, StringComparison.Ordinal);
        Assert.Contains("IDisposable", source, StringComparison.Ordinal);
        Assert.Contains("OnNavigatedTo", source, StringComparison.Ordinal);
        Assert.Contains("OnNavigatedFrom", source, StringComparison.Ordinal);
        Assert.Contains("IBurnInConfigDirtyState", source, StringComparison.Ordinal);
        Assert.Contains("RunFindTravelBatchAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MoveAbsoluteAsync", source, StringComparison.Ordinal);
        Assert.Contains("BeginInvoke", source, StringComparison.Ordinal);
        Assert.Contains("DiscardUnsavedConfirmMessage", source, StringComparison.Ordinal);
        Assert.DoesNotContain("dispatcher.Invoke(action)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("new AsyncDelegateCommand", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PauseAsync", source, StringComparison.Ordinal);
        Assert.Equal("RecipeView", ViewNames.Recipe);
        Assert.Equal(2, DebugDefaults.FindTravelSafetyDistance);
        Assert.Equal(1000, DebugDefaults.FindTravelMaxDistance);
    }

    [Fact]
    public void Shell_registers_recipe_for_content_region_navigation()
    {
        var registration = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Composition", "AppShellRegistration.cs"));
        Assert.Contains("RegisterForNavigation<RecipeView, RecipeViewModel>(ViewNames.Recipe)", registration, StringComparison.Ordinal);

        var catalog = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Navigation", "NavigationCatalog.cs"));
        Assert.Contains("ViewNames.Recipe", catalog, StringComparison.Ordinal);
        Assert.Contains("老化配置", catalog, StringComparison.Ordinal);

        Assert.False(File.Exists(Path.Combine(RepoRoot(), "src", "AgingTool.App", "ViewModels", "PageViewModels.cs")));
        Assert.Contains("RecipeViewModel", registration, StringComparison.Ordinal);
        Assert.DoesNotContain("老化配置页将在后续任务实现。", registration, StringComparison.Ordinal);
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
