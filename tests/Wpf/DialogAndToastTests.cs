using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Tests.Wpf.Fakes;
using System.IO;

namespace AgingTool.Tests.Wpf;

public class DialogAndToastTests
{
    [Fact]
    public void Confirm_defaults_to_no_and_enter_does_not_confirm()
    {
        Assert.False(ConfirmDialogPolicy.DefaultResult);
        Assert.False(ConfirmDialogPolicy.ResultFromEnterKey());
        Assert.False(ConfirmDialogPolicy.ResultFromEscapeKey());
        Assert.Equal("否", ConfirmDialogPolicy.NoText);
        Assert.Equal("是", ConfirmDialogPolicy.YesText);

        var presenter = new RecordingConfirmPresenter { EnterPressed = true };
        var dialogs = new AppDialogs(presenter);
        Assert.False(dialogs.Confirm("放弃未保存的修改？"));
        Assert.Equal("放弃未保存的修改？", presenter.LastMessage);
    }

    [Fact]
    public void Confirm_returns_yes_only_when_the_presenter_accepts()
    {
        var presenter = new RecordingConfirmPresenter { ExplicitAnswer = true };
        var dialogs = new AppDialogs(presenter);
        Assert.True(dialogs.Confirm("继续？"));
    }

    [Fact]
    public void Confirm_xaml_marks_no_as_the_default_button()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AgingTool.App", "Dialogs", "ConfirmDialog.xaml"));
        Assert.Contains("x:Name=\"NoButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("IsDefault=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("IsCancel=\"True\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Content=\"否\"", xaml, StringComparison.Ordinal);

        var yesIndex = xaml.IndexOf("x:Name=\"YesButton\"", StringComparison.Ordinal);
        var noIndex = xaml.IndexOf("x:Name=\"NoButton\"", StringComparison.Ordinal);
        Assert.True(yesIndex >= 0 && noIndex > yesIndex);
        var yesBlock = xaml[yesIndex..noIndex];
        Assert.Contains("IsDefault=\"False\"", yesBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("IDialogService", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Toast_queue_keeps_newest_items_and_honors_capacity()
    {
        var clock = new ManualTimeProvider();
        var toasts = new ToastService(clock, TimeSpan.FromSeconds(4));
        var changed = 0;
        toasts.Changed += () => changed++;

        for (var i = 1; i <= 6; i++)
        {
            toasts.Show("消息" + i, ToastKind.Info);
        }

        Assert.Equal(ToastService.MaxVisible, toasts.Visible.Count);
        Assert.Equal("消息2", toasts.Visible[0].Message);
        Assert.Equal("消息6", toasts.Visible[^1].Message);
        Assert.Equal(6, changed);
    }

    [Fact]
    public void Toast_tick_removes_expired_items()
    {
        var clock = new ManualTimeProvider();
        var toasts = new ToastService(clock, TimeSpan.FromSeconds(4));
        toasts.Show("即将消失", ToastKind.Warning);
        Assert.Single(toasts.Visible);

        clock.Advance(TimeSpan.FromSeconds(3));
        toasts.Tick();
        Assert.Single(toasts.Visible);

        clock.Advance(TimeSpan.FromSeconds(2));
        toasts.Tick();
        Assert.Empty(toasts.Visible);
    }

    [Fact]
    public void Toast_dismiss_removes_one_item()
    {
        var toasts = new ToastService(new ManualTimeProvider());
        toasts.Show("保留", ToastKind.Success);
        toasts.Show("删除", ToastKind.Error);
        var remove = toasts.Visible.Single(item => item.Message == "删除");
        toasts.Dismiss(remove.Id);
        Assert.Equal(["保留"], toasts.Visible.Select(item => item.Message));
    }

    [Fact]
    public void Toast_host_view_model_tracks_the_service_queue()
    {
        var clock = new ManualTimeProvider();
        var toasts = new ToastService(clock, TimeSpan.FromSeconds(2));
        var host = new ToastHostViewModel(toasts);
        toasts.Show("hello");
        Assert.Single(host.Items);

        host.DismissCommand.Execute(host.Items[0]);
        Assert.Empty(host.Items);

        toasts.Show("bye");
        clock.Advance(TimeSpan.FromSeconds(3));
        host.Tick();
        Assert.Empty(host.Items);
    }

    [Fact]
    public void Toast_host_view_model_refreshes_when_show_runs_off_the_ui_thread()
    {
        var toasts = new ToastService(new ManualTimeProvider());
        var host = new ToastHostViewModel(toasts);
        Exception? error = null;
        var worker = new Thread(() =>
        {
            try
            {
                toasts.Show("后台提示", ToastKind.Warning);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        worker.Start();
        worker.Join();

        Assert.Null(error);
        Assert.Single(host.Items);
        Assert.Equal("后台提示", host.Items[0].Message);
        Assert.Equal(ToastKind.Warning, host.Items[0].Kind);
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
