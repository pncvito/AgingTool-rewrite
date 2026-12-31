using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Modules.Audit;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Regions;

namespace AgingTool.Tests.Wpf;

public class OperationLogViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 10, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Fact]
    public void Default_filter_is_today_and_query_uses_that_day()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "ok", success: true);
        harness.Log.Add(Now.AddDays(-1), "admin", "账号", "登录", "yesterday", success: true);

        harness.ViewModel.Query();

        Assert.Equal(Today.ToDateTime(TimeOnly.MinValue), harness.ViewModel.Day);
        Assert.Equal(Today, harness.Log.LastQuery!.Day);
        Assert.Equal("登录", Assert.Single(harness.ViewModel.Entries).Action);
        Assert.False(harness.ViewModel.ShowIntegrityWarning);
    }

    [Fact]
    public void Query_filters_by_user_category_and_keyword()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "operator", "账号", "登录失败", "密码错误", success: false);
        harness.Log.Add(Now.AddSeconds(1), "engineer", "手动调试", "点动", "互锁拒绝", success: false);
        harness.Log.Add(Now.AddSeconds(2), "admin", "配置", "保存配置", "BurnIn.json", success: true);

        harness.ViewModel.UserName = "OPERATOR";
        harness.ViewModel.Query();
        Assert.Equal("登录失败", Assert.Single(harness.ViewModel.Entries).Action);

        harness.ViewModel.UserName = "";
        harness.ViewModel.Category = "手动调试";
        harness.ViewModel.Query();
        Assert.Equal("点动", Assert.Single(harness.ViewModel.Entries).Action);

        harness.ViewModel.Category = OperationLogViewModel.AllCategoriesLabel;
        harness.ViewModel.Keyword = "BurnIn";
        harness.ViewModel.Query();
        Assert.Equal("保存配置", Assert.Single(harness.ViewModel.Entries).Action);
        Assert.Equal("BurnIn", harness.Log.LastQuery!.Keyword);
    }

    [Fact]
    public void Query_shows_newest_first_and_marks_failures()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "first", success: true);
        harness.Log.Add(Now.AddSeconds(5), "admin", "账号", "登录失败", "second", success: false);

        harness.ViewModel.Query();

        Assert.Equal(["登录失败", "登录"], harness.ViewModel.Entries.Select(row => row.Action));
        Assert.False(harness.ViewModel.Entries[0].Success);
        Assert.Equal("失败", harness.ViewModel.Entries[0].ResultText);
        Assert.True(harness.ViewModel.Entries[1].Success);
        Assert.Equal("成功", harness.ViewModel.Entries[1].ResultText);
    }

    [Fact]
    public void Display_caps_at_latest_1000_rows()
    {
        var harness = Harness.Create();
        for (var index = 0; index < 1001; index++)
        {
            harness.Log.Add(
                Now.AddSeconds(index),
                "operator",
                "账号",
                "登录",
                index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                success: true);
        }

        harness.ViewModel.Query();

        Assert.Equal(1001, harness.ViewModel.MatchedCount);
        Assert.Equal(OperationLogViewModel.DisplayLimit, harness.ViewModel.Entries.Count);
        Assert.Equal("1000", harness.ViewModel.Entries[0].Detail);
        Assert.Equal("1", harness.ViewModel.Entries[^1].Detail);
        Assert.DoesNotContain(harness.ViewModel.Entries, row => row.Detail == "0");
        Assert.Contains("1000", harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void Integrity_banner_is_visible_when_the_log_is_tampered_or_gapped()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "kept", success: true);
        harness.Log.Integrity = AuditIntegrity.Broken("2026-12-23 的操作日志已被修改。");

        harness.ViewModel.Query();

        Assert.True(harness.ViewModel.ShowIntegrityWarning);
        Assert.Contains("已被修改", harness.ViewModel.IntegrityMessage, StringComparison.Ordinal);
        Assert.Single(harness.ViewModel.Entries);

        harness.Log.Integrity = AuditIntegrity.Broken("2026-12-23 第 2 行之前的记录缺失（被删除过）");
        harness.ViewModel.Query();
        Assert.True(harness.ViewModel.ShowIntegrityWarning);
        Assert.Contains("缺失", harness.ViewModel.IntegrityMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Integrity_banner_stays_hidden_when_the_chain_is_intact()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "ok", success: true);

        harness.ViewModel.Query();

        Assert.False(harness.ViewModel.ShowIntegrityWarning);
        Assert.Equal("", harness.ViewModel.IntegrityMessage);
    }

    [Fact]
    public async Task Export_writes_the_full_filtered_set_under_Burnin_Report()
    {
        var harness = Harness.Create();
        for (var index = 0; index < 1001; index++)
        {
            harness.Log.Add(
                Now.AddSeconds(index),
                "operator",
                "账号",
                "登录失败",
                index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                success: false);
        }

        harness.Log.Add(Now.AddSeconds(2000), "admin", "配置", "保存配置", "skip-me", success: true);
        harness.ViewModel.UserName = "operator";
        harness.ViewModel.Category = "账号";
        harness.ViewModel.Query();
        Assert.Equal(1000, harness.ViewModel.Entries.Count);

        await harness.ViewModel.ExportAsync();

        Assert.NotNull(harness.Log.LastExportPath);
        var relative = Path.GetRelativePath(harness.Directory, harness.Log.LastExportPath!);
        Assert.StartsWith(Path.Combine("Burnin", "Report", "OperationLog_"), relative, StringComparison.Ordinal);
        Assert.EndsWith(".csv", relative, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("operator", harness.Log.LastExportQuery!.UserName);
        Assert.Equal("账号", harness.Log.LastExportQuery.Category);
        Assert.Equal(Today, harness.Log.LastExportQuery.Day);

        var csv = await File.ReadAllTextAsync(harness.Log.LastExportPath!);
        Assert.Equal(1002, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.DoesNotContain("skip-me", csv, StringComparison.Ordinal);
        Assert.Contains("1000", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ac37_2_export_keeps_every_filtered_row_beyond_the_screen_cap()
    {
        var harness = Harness.Create();
        for (var index = 0; index < 1001; index++)
        {
            harness.Log.Add(
                Now.AddSeconds(index),
                "operator",
                "账号",
                "登录失败",
                "row-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                success: false);
        }

        harness.ViewModel.Query();
        Assert.Equal(OperationLogViewModel.DisplayLimit, harness.ViewModel.Entries.Count);

        await harness.ViewModel.ExportAsync();

        var csv = await File.ReadAllTextAsync(harness.Log.LastExportPath!);
        Assert.Contains("row-0", csv, StringComparison.Ordinal);
        Assert.Contains("row-1000", csv, StringComparison.Ordinal);
        Assert.Equal(1002, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("已导出操作日志", StringComparison.Ordinal));
        Assert.Contains(harness.Log.Recorded, write => write.Action == "导出操作日志" && write.Success);
        Assert.Equal("admin", harness.Log.Recorded[^1].UserName);
    }

    [Fact]
    public async Task Export_failure_shows_the_error_and_does_not_claim_success()
    {
        var harness = Harness.Create();
        harness.Log.ExportResult = OperationResult.Fail("导出操作日志失败：磁盘已满");

        await harness.ViewModel.ExportAsync();

        Assert.Contains("磁盘已满", Assert.Single(harness.Dialogs.Informs), StringComparison.Ordinal);
        Assert.Empty(harness.Toasts.Visible);
        Assert.Contains(harness.Log.Recorded, write => write.Action == "导出操作日志" && !write.Success);
    }

    [Fact]
    public async Task Overlapping_queries_apply_only_the_last_result()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "first", success: true);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Log.QueryHold = hold;
        harness.Log.QueryEntered = entered;

        var first = harness.ViewModel.QueryAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        harness.Log.QueryHold = null;
        harness.Log.QueryEntered = null;
        harness.Log.Store.Clear();
        harness.Log.Add(Now.AddSeconds(1), "admin", "账号", "登录", "second", success: true);
        await harness.ViewModel.QueryAsync();

        Assert.Equal("second", Assert.Single(harness.ViewModel.Entries).Detail);
        hold.TrySetResult();
        await first;
        Assert.Equal("second", Assert.Single(harness.ViewModel.Entries).Detail);
    }

    [Fact]
    public async Task Navigate_back_during_export_does_not_start_a_query_or_enable_buttons()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "kept", success: true);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Log.ExportHold = hold;
        harness.Log.ExportEntered = entered;

        var export = harness.ViewModel.ExportAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var queriesDuringExport = harness.Log.QueryCalls;

        harness.ViewModel.OnNavigatedFrom(new NavigationContext(
            null!,
            new Uri(ViewNames.OperationLog, UriKind.Relative)));
        harness.ViewModel.OnNavigatedTo(new NavigationContext(
            null!,
            new Uri(ViewNames.OperationLog, UriKind.Relative)));

        Assert.Equal(queriesDuringExport, harness.Log.QueryCalls);
        Assert.False(harness.ViewModel.QueryCommand.CanExecute());
        Assert.False(harness.ViewModel.ExportCommand.CanExecute());
        Assert.False(export.IsCompleted);

        hold.TrySetResult();
        await export;
        Assert.True(harness.ViewModel.QueryCommand.CanExecute());
        Assert.True(harness.ViewModel.ExportCommand.CanExecute());
    }

    [Fact]
    public void Navigate_to_loads_today_logs()
    {
        var harness = Harness.Create();
        harness.Log.Add(Now, "admin", "账号", "登录", "nav", success: true);

        harness.ViewModel.OnNavigatedTo(new NavigationContext(
            null!,
            new Uri(ViewNames.OperationLog, UriKind.Relative)));

        Assert.True(harness.ViewModel.IsActive);
        Assert.Equal("nav", Assert.Single(harness.ViewModel.Entries).Detail);
    }

    [Fact]
    public async Task Real_operation_log_tamper_shows_banner_and_export_uses_spec_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "AgingTool-T24-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var log = new OperationLog(root);
            var morning = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
            log.Record(new OperationLogWrite
            {
                Category = "账号",
                Action = "登录失败",
                Detail = "detail-token",
                Success = false,
                UserName = "operator",
                Time = morning,
            });
            log.Record(new OperationLogWrite
            {
                Category = "配置",
                Action = "保存配置",
                Detail = "kept",
                Success = true,
                UserName = "admin",
                Time = morning.AddSeconds(1),
            });
            await log.FlushAsync();

            var path = AppPaths.Combine(root, AppPaths.AuditFile(Today));
            var lines = await File.ReadAllLinesAsync(path);
            lines[0] = lines[0].Replace("detail-token", "tampered-token", StringComparison.Ordinal);
            await File.WriteAllLinesAsync(path, lines);

            var auth = new FakeAuthService();
            auth.SignIn("admin", UserRole.Admin);
            var dialogs = new RecordingDialogs();
            var toasts = new ToastService(new FixedClock(Now));
            var vm = new OperationLogViewModel(log, auth, dialogs, toasts, root, new FixedClock(Now));
            await vm.QueryAsync();

            Assert.True(vm.ShowIntegrityWarning);
            Assert.Contains("被修改", vm.IntegrityMessage, StringComparison.Ordinal);
            Assert.Equal(2, vm.Entries.Count);

            vm.Category = "账号";
            await vm.QueryAsync();
            Assert.Equal("tampered-token", Assert.Single(vm.Entries).Detail);

            await vm.ExportAsync();
            var exported = Directory.GetFiles(AppPaths.Combine(root, AppPaths.ReportDirectory), "OperationLog_*.csv");
            var csvPath = Assert.Single(exported);
            var csv = await File.ReadAllTextAsync(csvPath);
            Assert.Contains("tampered-token", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("保存配置", csv, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class Harness : IDisposable
    {
        private Harness(
            string directory,
            FakeOperationLog log,
            RecordingDialogs dialogs,
            ToastService toasts,
            OperationLogViewModel viewModel)
        {
            Directory = directory;
            Log = log;
            Dialogs = dialogs;
            Toasts = toasts;
            ViewModel = viewModel;
        }

        public string Directory { get; }

        public FakeOperationLog Log { get; }

        public RecordingDialogs Dialogs { get; }

        public ToastService Toasts { get; }

        public OperationLogViewModel ViewModel { get; }

        public static Harness Create()
        {
            var directory = Path.Combine(Path.GetTempPath(), "AgingTool-T24-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            var log = new FakeOperationLog();
            var auth = new FakeAuthService();
            auth.SignIn("admin", UserRole.Admin);
            var dialogs = new RecordingDialogs();
            var toasts = new ToastService(new FixedClock(Now));
            var vm = new OperationLogViewModel(log, auth, dialogs, toasts, directory, new FixedClock(Now));
            return new Harness(directory, log, dialogs, toasts, vm);
        }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
