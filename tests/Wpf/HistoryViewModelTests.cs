using System.IO;
using AgingTool.App.Navigation;
using AgingTool.App.Services;
using AgingTool.App.ViewModels;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Wpf.Fakes;
using Prism.Regions;

namespace AgingTool.Tests.Wpf;

public class HistoryViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 10, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Fact]
    public void Default_filter_is_last_30_days_and_query_uses_that_range()
    {
        var harness = Harness.Create();
        harness.History.Add("in-range", Now.AddDays(-29), Now.AddDays(-29).AddHours(1), "admin");
        harness.History.Add("too-old", Now.AddDays(-30), Now.AddDays(-30).AddHours(1), "admin");

        harness.ViewModel.Query();

        Assert.Equal(HistoryViewModel.DefaultDays, 30);
        Assert.Equal(Today.AddDays(1 - HistoryViewModel.DefaultDays).ToDateTime(TimeOnly.MinValue), harness.ViewModel.FromDate);
        Assert.Equal(Today.ToDateTime(TimeOnly.MinValue), harness.ViewModel.ToDate);
        Assert.Equal(Today.AddDays(1 - HistoryViewModel.DefaultDays), harness.History.LastQuery!.From);
        Assert.Equal(Today, harness.History.LastQuery.To);
        Assert.Null(harness.History.LastQuery.OperatorName);
        Assert.Equal("in-range", Assert.Single(harness.ViewModel.Entries).Id);
        Assert.DoesNotContain(harness.ViewModel.Entries, row => row.Id == "too-old");
    }

    [Fact]
    public void Query_filters_by_operator_contains_match()
    {
        var harness = Harness.Create();
        harness.History.Add("op-run", Now, Now.AddHours(1), "operator");
        harness.History.Add("admin-run", Now.AddMinutes(1), Now.AddHours(1), "admin");

        harness.ViewModel.OperatorName = "OPERATOR";
        harness.ViewModel.Query();

        Assert.Equal("op-run", Assert.Single(harness.ViewModel.Entries).Id);
        Assert.Equal("OPERATOR", harness.History.LastQuery!.OperatorName);
        Assert.Contains("operator", harness.ViewModel.OperatorOptions);
        Assert.Contains("admin", harness.ViewModel.OperatorOptions);
        Assert.Equal(HistoryViewModel.AllOperatorsLabel, harness.ViewModel.OperatorOptions[0]);
    }

    [Fact]
    public void Query_shows_newest_first_and_marks_failed_runs()
    {
        var harness = Harness.Create();
        harness.History.Add("first", Now, Now.AddMinutes(10), "admin", StoredFinalState.Completed);
        harness.History.Add("second", Now.AddMinutes(5), Now.AddMinutes(20), "admin", StoredFinalState.Failed);

        harness.ViewModel.Query();

        Assert.Equal(["second", "first"], harness.ViewModel.Entries.Select(row => row.Id));
        Assert.False(harness.ViewModel.Entries[0].Success);
        Assert.Equal("故障", harness.ViewModel.Entries[0].ResultText);
        Assert.True(harness.ViewModel.Entries[1].Success);
        Assert.Equal("完成", harness.ViewModel.Entries[1].ResultText);
        Assert.Contains("告警", harness.ViewModel.Entries[0].AlarmAccuracyText, StringComparison.Ordinal);
        Assert.Contains("1045-001", harness.ViewModel.Entries[0].LineStationText, StringComparison.Ordinal);
    }

    [Fact]
    public void Display_caps_at_latest_200_rows()
    {
        var harness = Harness.Create();
        for (var index = 0; index < 201; index++)
        {
            harness.History.Add(
                "run-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Now.AddMinutes(index),
                Now.AddMinutes(index).AddMinutes(5),
                "operator");
        }

        harness.ViewModel.Query();

        Assert.Equal(201, harness.ViewModel.MatchedCount);
        Assert.Equal(HistoryViewModel.DisplayLimit, harness.ViewModel.Entries.Count);
        Assert.Equal("run-200", harness.ViewModel.Entries[0].Id);
        Assert.Equal("run-1", harness.ViewModel.Entries[^1].Id);
        Assert.DoesNotContain(harness.ViewModel.Entries, row => row.Id == "run-0");
        Assert.Contains("200", harness.ViewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("共 201 条", harness.ViewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_report_uses_selected_run_end_date_and_toasts_the_path()
    {
        var harness = Harness.Create();
        var ended = Now.AddDays(-2);
        harness.History.Add("ended", ended.AddHours(-1), ended, "admin");
        harness.ViewModel.Query();
        harness.ViewModel.SelectedRun = Assert.Single(harness.ViewModel.Entries);

        await harness.ViewModel.GenerateReportAsync();

        var day = DateOnly.FromDateTime(ended.DateTime);
        Assert.Equal(day, harness.Reports.LastGeneratedDay);
        var relative = AppPaths.DailyReportFile(day);
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains(relative, StringComparison.Ordinal));
        Assert.Contains(harness.Log.Recorded, write => write.Action == "生成日报表" && write.Success);
        Assert.Empty(harness.Dialogs.Informs);
    }

    [Fact]
    public async Task Generate_report_without_selection_uses_the_filter_end_date()
    {
        var harness = Harness.Create();
        harness.ViewModel.ToDate = Today.AddDays(-1).ToDateTime(TimeOnly.MinValue);

        await harness.ViewModel.GenerateReportAsync();

        Assert.Equal(Today.AddDays(-1), harness.Reports.LastGeneratedDay);
        Assert.Contains(
            harness.Toasts.Visible,
            item => item.Message.Contains(AppPaths.DailyReportFile(Today.AddDays(-1)), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Generate_report_empty_day_shows_chinese_error()
    {
        var harness = Harness.Create();
        harness.Reports.GenerateError = new InvalidOperationException("当天没有已结束的老化运行记录，无法生成报表");

        await harness.ViewModel.GenerateReportAsync();

        Assert.Contains("无法生成报表", Assert.Single(harness.Dialogs.Informs), StringComparison.Ordinal);
        Assert.Empty(harness.Toasts.Visible);
        Assert.Contains(harness.Log.Recorded, write => write.Action == "生成日报表" && !write.Success);
    }

    [Fact]
    public async Task Generate_report_locked_file_shows_chinese_error()
    {
        var harness = Harness.Create();
        harness.Reports.GenerateError = new IOException("日报表文件正在使用，请关闭后重试。");

        await harness.ViewModel.GenerateReportAsync();

        Assert.Contains("正在使用", Assert.Single(harness.Dialogs.Informs), StringComparison.Ordinal);
        Assert.Contains("请关闭后重试", harness.Dialogs.Informs[0], StringComparison.Ordinal);
        Assert.Empty(harness.Toasts.Visible);
    }

    [Fact]
    public async Task Ac35_1_export_starts_with_bom_and_escapes_formula_leads()
    {
        var harness = Harness.Create();
        var session = harness.History.Add("csv-run", Now.AddHours(-1), Now, "=1+1", StoredFinalState.Failed);
        session.FailureReason = "+alarm";
        session.RecipeName = "@recipe";
        var path = Path.Combine(harness.Directory, "history.csv");
        harness.FileSave.NextPath = path;

        await harness.ViewModel.ExportAsync();

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = CsvField.Utf8Bom.GetString(bytes);
        Assert.Contains("'=1+1", text, StringComparison.Ordinal);
        Assert.Contains("'+alarm", text, StringComparison.Ordinal);
        Assert.Contains("'@recipe", text, StringComparison.Ordinal);
        Assert.Contains("运行Id", text, StringComparison.Ordinal);
        Assert.Contains("csv-run", text, StringComparison.Ordinal);
        Assert.Contains(harness.Toasts.Visible, item => item.Message.Contains("已导出历史记录", StringComparison.Ordinal));
        Assert.Equal(1, harness.FileSave.Calls);
    }

    [Fact]
    public async Task Ac35_2_export_keeps_every_filtered_row_beyond_the_screen_cap()
    {
        var harness = Harness.Create();
        for (var index = 0; index < 201; index++)
        {
            harness.History.Add(
                "run-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Now.AddMinutes(index),
                Now.AddMinutes(index).AddMinutes(5),
                "operator");
        }

        harness.History.Add("skip-me", Now.AddMinutes(300), Now.AddMinutes(310), "admin");
        harness.ViewModel.OperatorName = "operator";
        harness.ViewModel.Query();
        Assert.Equal(HistoryViewModel.DisplayLimit, harness.ViewModel.Entries.Count);

        var path = Path.Combine(harness.Directory, "history-all.csv");
        harness.FileSave.NextPath = path;
        await harness.ViewModel.ExportAsync();

        var csv = await File.ReadAllTextAsync(path);
        Assert.Contains("run-0", csv, StringComparison.Ordinal);
        Assert.Contains("run-200", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("skip-me", csv, StringComparison.Ordinal);
        Assert.Equal(202, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal("operator", harness.History.LastQuery!.OperatorName);
    }

    [Fact]
    public async Task Export_cancel_does_not_write_or_toast()
    {
        var harness = Harness.Create();
        harness.History.Add("kept", Now, Now.AddHours(1), "admin");
        harness.FileSave.NextPath = null;

        await harness.ViewModel.ExportAsync();

        Assert.Equal(1, harness.FileSave.Calls);
        Assert.Empty(harness.Toasts.Visible);
        Assert.Empty(Directory.GetFiles(harness.Directory, "*.csv"));
    }

    [Fact]
    public void Navigate_to_loads_the_default_history_range()
    {
        var harness = Harness.Create();
        harness.History.Add("nav", Now, Now.AddHours(1), "admin");

        harness.ViewModel.OnNavigatedTo(new NavigationContext(
            null!,
            new Uri(ViewNames.History, UriKind.Relative)));

        Assert.True(harness.ViewModel.IsActive);
        Assert.Equal("nav", Assert.Single(harness.ViewModel.Entries).Id);
    }

    [Fact]
    public void Show_all_resets_the_default_30_day_range_and_operator()
    {
        var harness = Harness.Create();
        harness.History.Add("recent", Now, Now.AddHours(1), "admin");
        harness.ViewModel.OperatorName = "admin";
        harness.ViewModel.FromDate = Today.AddDays(-2).ToDateTime(TimeOnly.MinValue);
        harness.ViewModel.ShowAllCommand.Execute();

        Assert.Equal(HistoryViewModel.AllOperatorsLabel, harness.ViewModel.OperatorName);
        Assert.Equal(Today.AddDays(1 - HistoryViewModel.DefaultDays).ToDateTime(TimeOnly.MinValue), harness.ViewModel.FromDate);
        Assert.Equal("recent", Assert.Single(harness.ViewModel.Entries).Id);
    }

    [Fact]
    public async Task Overlapping_queries_apply_only_the_last_result()
    {
        var harness = Harness.Create();
        harness.History.Add("first", Now, Now.AddHours(1), "admin");
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.History.QueryHold = hold;
        harness.History.QueryEntered = entered;

        var first = harness.ViewModel.QueryAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        harness.History.QueryHold = null;
        harness.History.QueryEntered = null;
        harness.History.Store.Clear();
        harness.History.Add("second", Now.AddMinutes(1), Now.AddHours(1), "admin");
        await harness.ViewModel.QueryAsync();

        Assert.Equal("second", Assert.Single(harness.ViewModel.Entries).Id);
        hold.TrySetResult();
        await first;
        Assert.Equal("second", Assert.Single(harness.ViewModel.Entries).Id);
        Assert.True(harness.ViewModel.QueryCommand.CanExecute());
    }

    [Fact]
    public async Task Navigate_back_during_export_does_not_start_a_query_or_enable_buttons()
    {
        var harness = Harness.Create();
        harness.History.Add("kept", Now, Now.AddHours(1), "admin");
        harness.FileSave.NextPath = Path.Combine(harness.Directory, "history.csv");
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.History.QueryHold = hold;
        harness.History.QueryEntered = entered;

        var export = harness.ViewModel.ExportAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var queriesDuringExport = harness.History.QueryCalls;

        harness.ViewModel.OnNavigatedFrom(new NavigationContext(
            null!,
            new Uri(ViewNames.History, UriKind.Relative)));
        harness.ViewModel.OnNavigatedTo(new NavigationContext(
            null!,
            new Uri(ViewNames.History, UriKind.Relative)));

        Assert.Equal(queriesDuringExport, harness.History.QueryCalls);
        Assert.False(harness.ViewModel.QueryCommand.CanExecute());
        Assert.False(harness.ViewModel.ExportCommand.CanExecute());
        Assert.False(export.IsCompleted);

        hold.TrySetResult();
        await export;
        Assert.True(harness.ViewModel.QueryCommand.CanExecute());
        Assert.True(harness.ViewModel.ExportCommand.CanExecute());
    }

    private sealed class Harness : IDisposable
    {
        private Harness(
            string directory,
            FakeHistoryService history,
            FakeBurnInReportService reports,
            FakeOperationLog log,
            RecordingDialogs dialogs,
            ToastService toasts,
            FakeFileSaveDialog fileSave,
            HistoryViewModel viewModel)
        {
            Directory = directory;
            History = history;
            Reports = reports;
            Log = log;
            Dialogs = dialogs;
            Toasts = toasts;
            FileSave = fileSave;
            ViewModel = viewModel;
        }

        public string Directory { get; }

        public FakeHistoryService History { get; }

        public FakeBurnInReportService Reports { get; }

        public FakeOperationLog Log { get; }

        public RecordingDialogs Dialogs { get; }

        public ToastService Toasts { get; }

        public FakeFileSaveDialog FileSave { get; }

        public HistoryViewModel ViewModel { get; }

        public static Harness Create()
        {
            var directory = Path.Combine(Path.GetTempPath(), "AgingTool-T23-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            var history = new FakeHistoryService();
            var reports = new FakeBurnInReportService();
            var log = new FakeOperationLog();
            var auth = new FakeAuthService();
            auth.SignIn("admin", UserRole.Admin);
            var dialogs = new RecordingDialogs();
            var toasts = new ToastService(new FixedClock(Now));
            var fileSave = new FakeFileSaveDialog();
            var vm = new HistoryViewModel(
                history,
                reports,
                auth,
                log,
                dialogs,
                toasts,
                fileSave,
                new FixedClock(Now));
            return new Harness(directory, history, reports, log, dialogs, toasts, fileSave, vm);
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
