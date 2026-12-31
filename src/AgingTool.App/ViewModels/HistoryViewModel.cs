using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Report;
using AgingTool.Shared.Infrastructure;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 历史记录页。默认最近 30 天，可按操作员过滤；界面最多显示最新 200 条；
/// 导出为筛选全量 CSV（SPEC FR-35、§5.6、AC-35.*）。
/// </summary>
public sealed class HistoryViewModel : BindableBase, INavigationAware, IDisposable
{
    public const int DefaultDays = 30;

    public const int DisplayLimit = 200;

    public const string AllOperatorsLabel = "全部";

    private readonly IHistoryService _history;
    private readonly IBurnInReportService _reports;
    private readonly IAuthService _auth;
    private readonly IOperationLog _operationLog;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly IFileSaveDialog _fileSave;
    private readonly TimeProvider _clock;
    private readonly Action<Action> _dispatch;
    private readonly Action _authChangedHandler;
    private bool _disposed;
    private DateTime? _fromDate;
    private DateTime? _toDate;
    private string _operatorName = AllOperatorsLabel;
    private string _statusText = "";
    private string _emptyText = "没有符合条件的历史记录。";
    private bool _busy;
    private bool _exclusiveBusy;
    private int _queryGeneration;
    private int _busyGeneration;
    private int _matchedCount;
    private HistoryRowViewModel? _selectedRun;
    private HistoryQuery _lastQuery = new();

    public HistoryViewModel(
        IHistoryService history,
        IBurnInReportService reports,
        IAuthService auth,
        IOperationLog operationLog,
        IDialogs dialogs,
        IToastService toasts,
        IFileSaveDialog fileSave)
        : this(
            history,
            reports,
            auth,
            operationLog,
            dialogs,
            toasts,
            fileSave,
            TimeProvider.System,
            UiDispatch.BeginInvoke)
    {
    }

    internal HistoryViewModel(
        IHistoryService history,
        IBurnInReportService reports,
        IAuthService auth,
        IOperationLog operationLog,
        IDialogs dialogs,
        IToastService toasts,
        IFileSaveDialog fileSave,
        TimeProvider clock)
        : this(history, reports, auth, operationLog, dialogs, toasts, fileSave, clock, UiDispatch.BeginInvoke)
    {
    }

    internal HistoryViewModel(
        IHistoryService history,
        IBurnInReportService reports,
        IAuthService auth,
        IOperationLog operationLog,
        IDialogs dialogs,
        IToastService toasts,
        IFileSaveDialog fileSave,
        TimeProvider clock,
        Action<Action> dispatch)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _reports = reports ?? throw new ArgumentNullException(nameof(reports));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _operationLog = operationLog ?? throw new ArgumentNullException(nameof(operationLog));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _fileSave = fileSave ?? throw new ArgumentNullException(nameof(fileSave));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        ApplyDefaultDates();
        QueryCommand = new DelegateCommand(ExecuteQuery, CanRun);
        ShowAllCommand = new DelegateCommand(ShowAll, CanRun);
        GenerateReportCommand = new DelegateCommand(ExecuteGenerateReport, CanRun);
        ExportCommand = new DelegateCommand(ExecuteExport, CanRun);

        _authChangedHandler = () => Dispatch(RaiseBusy);
        _auth.CurrentChanged += _authChangedHandler;
    }

    public string Title { get; } = "历史记录";

    public ObservableCollection<HistoryRowViewModel> Entries { get; } = [];

    public ObservableCollection<string> OperatorOptions { get; } = [AllOperatorsLabel];

    public DelegateCommand QueryCommand { get; }

    public DelegateCommand ShowAllCommand { get; }

    public DelegateCommand GenerateReportCommand { get; }

    public DelegateCommand ExportCommand { get; }

    public DateTime? FromDate
    {
        get => _fromDate;
        set => SetProperty(ref _fromDate, value);
    }

    public DateTime? ToDate
    {
        get => _toDate;
        set => SetProperty(ref _toDate, value);
    }

    public string OperatorName
    {
        get => _operatorName;
        set => SetProperty(ref _operatorName, string.IsNullOrWhiteSpace(value) ? AllOperatorsLabel : value);
    }

    public HistoryRowViewModel? SelectedRun
    {
        get => _selectedRun;
        set => SetProperty(ref _selectedRun, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string EmptyText
    {
        get => _emptyText;
        private set => SetProperty(ref _emptyText, value);
    }

    public int MatchedCount
    {
        get => _matchedCount;
        private set => SetProperty(ref _matchedCount, value);
    }

    public bool HasEntries => Entries.Count > 0;

    public string LineStation => _reports.LineStation ?? "";

    public bool IsActive { get; private set; }

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        RaisePropertyChanged(nameof(LineStation));
        RaiseBusy();
        if (!_busy)
        {
            Query();
        }
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _queryGeneration);
        _auth.CurrentChanged -= _authChangedHandler;
    }

    public void Query() => _ = QueryAsync();

    public async Task QueryAsync()
    {
        if (_disposed || _exclusiveBusy || !_auth.HasPermission(Permission.ViewStatus))
        {
            return;
        }

        var generation = Interlocked.Increment(ref _queryGeneration);
        var busyOwner = BeginBusy();
        try
        {
            var query = BuildQuery();
            _lastQuery = query;
            var rangeQuery = BuildRangeQuery();
            var operators = await _history.QueryAsync(rangeQuery).ConfigureAwait(true);
            var sessions = await _history.QueryAsync(query).ConfigureAwait(true);
            if (generation != Volatile.Read(ref _queryGeneration) || _disposed)
            {
                return;
            }

            ApplyOperatorOptions(operators);
            ApplyResult(sessions);
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _queryGeneration) || _disposed)
            {
                return;
            }

            Entries.Clear();
            SelectedRun = null;
            MatchedCount = 0;
            StatusText = "";
            EmptyText = "查询历史记录失败。";
            RaisePropertyChanged(nameof(HasEntries));
            _dialogs.Inform("查询历史记录失败：" + ex.Message);
        }
        finally
        {
            EndBusy(busyOwner);
        }
    }

    /// <summary>
    /// Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).
    /// Daily report uses the selected run's end date, otherwise the filter end date.
    /// </summary>
    public async Task GenerateReportAsync()
    {
        if (_busy || !CanRun())
        {
            return;
        }

        var busyOwner = BeginExclusiveBusy();
        try
        {
            var day = ResolveReportDay();
            await _reports.GenerateAsync(day).ConfigureAwait(true);
            var relative = AppPaths.DailyReportFile(day);
            RecordReport("生成日报表", relative, success: true);
            _toasts.Show("已生成日报表：" + relative, ToastKind.Success);
            StatusText = "已生成日报表 " + relative;
        }
        catch (InvalidOperationException ex)
        {
            RecordReport("生成日报表", ex.Message, success: false);
            _dialogs.Inform(FriendlyEmptyDay(ex.Message));
        }
        catch (FileNotFoundException ex)
        {
            RecordReport("生成日报表", ex.Message, success: false);
            _dialogs.Inform(string.IsNullOrWhiteSpace(ex.Message)
                ? "找不到报表模板 BurnInReportTemplate.xlsx。"
                : ex.Message);
        }
        catch (IOException ex)
        {
            RecordReport("生成日报表", ex.Message, success: false);
            _dialogs.Inform(FriendlyLockedFile(ex.Message));
        }
        catch (Exception ex)
        {
            RecordReport("生成日报表", ex.Message, success: false);
            _dialogs.Inform("生成日报表失败：" + ex.Message);
        }
        finally
        {
            EndExclusiveBusy(busyOwner);
        }
    }

    /// <summary>
    /// Export writes the full filtered set, not the 200-row screen cap (AC-35.2).
    /// CSV is UTF-8 with BOM and <see cref="CsvField.Escape"/> (AC-35.1).
    /// </summary>
    public async Task ExportAsync()
    {
        if (_busy || !CanRun())
        {
            return;
        }

        var busyOwner = BeginExclusiveBusy();
        try
        {
            var suffix = _clock.GetLocalNow().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var defaultName = "History_" + suffix + ".csv";
            var path = _fileSave.PickSavePath("导出历史记录", defaultName, "CSV 文件 (*.csv)|*.csv");
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            var query = BuildQuery();
            _lastQuery = query;
            var sessions = await _history.QueryAsync(query).ConfigureAwait(true);
            await WriteCsvAsync(path, sessions).ConfigureAwait(true);
            RecordReport("导出历史 CSV", path, success: true);
            _toasts.Show("已导出历史记录：" + path, ToastKind.Success);
            StatusText = "已导出到 " + path;
        }
        catch (Exception ex)
        {
            RecordReport("导出历史 CSV", ex.Message, success: false);
            _dialogs.Inform("导出历史 CSV 失败：" + ex.Message);
        }
        finally
        {
            EndExclusiveBusy(busyOwner);
        }
    }

    internal HistoryQuery BuildQuery()
    {
        var from = ToDateOnly(FromDate);
        var to = ToDateOnly(ToDate);
        if (from is { } start && to is { } end && start > end)
        {
            (from, to) = (end, start);
        }

        var operatorName = string.IsNullOrWhiteSpace(OperatorName) ||
            string.Equals(OperatorName, AllOperatorsLabel, StringComparison.Ordinal)
            ? null
            : OperatorName.Trim();
        return new HistoryQuery
        {
            From = from,
            To = to,
            OperatorName = operatorName,
        };
    }

    internal HistoryQuery LastQuery => _lastQuery;

    private void ExecuteQuery() => _ = QueryAsync();

    private void ExecuteGenerateReport() => _ = GenerateReportAsync();

    private void ExecuteExport() => _ = ExportAsync();

    private void ShowAll()
    {
        if (!CanRun())
        {
            return;
        }

        ApplyDefaultDates();
        OperatorName = AllOperatorsLabel;
        Query();
    }

    private void ApplyDefaultDates()
    {
        var today = Today();
        ToDate = today.ToDateTime(TimeOnly.MinValue);
        FromDate = today.AddDays(1 - DefaultDays).ToDateTime(TimeOnly.MinValue);
    }

    private HistoryQuery BuildRangeQuery()
    {
        var rangeQuery = new HistoryQuery
        {
            From = ToDateOnly(FromDate),
            To = ToDateOnly(ToDate),
        };
        if (rangeQuery.From is { } start && rangeQuery.To is { } end && start > end)
        {
            rangeQuery = new HistoryQuery { From = end, To = start };
        }

        return rangeQuery;
    }

    private void ApplyOperatorOptions(IReadOnlyList<AgingSessionRecord> sessions)
    {
        var names = sessions
            .Select(session => session.Operator?.Trim() ?? "")
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var selected = OperatorName;
        OperatorOptions.Clear();
        OperatorOptions.Add(AllOperatorsLabel);
        foreach (var name in names)
        {
            OperatorOptions.Add(name);
        }

        if (!string.IsNullOrWhiteSpace(selected) &&
            !OperatorOptions.Contains(selected) &&
            !string.Equals(selected, AllOperatorsLabel, StringComparison.Ordinal))
        {
            OperatorOptions.Add(selected);
        }

        OperatorName = selected;
    }

    private void ApplyResult(IReadOnlyList<AgingSessionRecord> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        var now = _clock.GetLocalNow();
        MatchedCount = sessions.Count;
        var previousId = SelectedRun?.Id;
        Entries.Clear();
        foreach (var session in sessions.Take(DisplayLimit))
        {
            Entries.Add(new HistoryRowViewModel(session, now));
        }

        SelectedRun = previousId is null
            ? null
            : Entries.FirstOrDefault(row => string.Equals(row.Id, previousId, StringComparison.Ordinal));
        StatusText = FormatStatus(MatchedCount, Entries.Count);
        EmptyText = "没有符合条件的历史记录。";
        RaisePropertyChanged(nameof(HasEntries));
        RaisePropertyChanged(nameof(LineStation));
    }

    private DateOnly ResolveReportDay()
    {
        if (SelectedRun is { } selected)
        {
            return selected.ReportDay;
        }

        return ToDateOnly(ToDate) ?? Today();
    }

    private async Task WriteCsvAsync(string filePath, IReadOnlyList<AgingSessionRecord> sessions)
    {
        var builder = new StringBuilder();
        AppendRow(
            builder,
            "运行Id",
            "开始时间",
            "结束时间",
            "时长",
            "模式",
            "计划循环",
            "完成循环",
            "操作员",
            "结果",
            "失败原因",
            "告警次数",
            "精度检查",
            "精度失败",
            "机台编号",
            "机台名称",
            "配方");

        var now = _clock.GetLocalNow();
        foreach (var session in sessions)
        {
            var row = new HistoryRowViewModel(session, now);
            var stats = session.Stats ?? new AgingRunStats();
            AppendRow(
                builder,
                session.Id,
                row.StartTimeText,
                row.EndTimeText,
                row.DurationText,
                session.RunMode.ToString(),
                session.TotalCycles.ToString(CultureInfo.InvariantCulture),
                session.CompletedCycles.ToString(CultureInfo.InvariantCulture),
                session.Operator,
                row.ResultText,
                session.FailureReason,
                stats.AlarmCount.ToString(CultureInfo.InvariantCulture),
                stats.AccuracyChecks.ToString(CultureInfo.InvariantCulture),
                stats.AccuracyFails.ToString(CultureInfo.InvariantCulture),
                session.MachineId,
                session.MachineName,
                session.RecipeName);
        }

        var encoding = CsvField.Utf8Bom;
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(builder.ToString());
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0);
        body.CopyTo(bytes, preamble.Length);

        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await AtomicFile.WriteAllBytesAsync(filePath, bytes).ConfigureAwait(true);
    }

    private void RecordReport(string action, string? detail, bool success)
    {
        try
        {
            _operationLog.Record(new OperationLogWrite
            {
                Category = "报表",
                Action = action,
                Detail = string.IsNullOrWhiteSpace(detail) ? action : detail,
                Success = success,
                UserName = _auth.Current?.UserName,
            });
        }
        catch (Exception)
        {
            // The report or CSV already finished; a failed audit write must not hide that result.
        }
    }

    private int BeginBusy()
    {
        _busy = true;
        RaiseBusy();
        return Interlocked.Increment(ref _busyGeneration);
    }

    private void EndBusy(int owner)
    {
        if (owner != Volatile.Read(ref _busyGeneration))
        {
            return;
        }

        _busy = false;
        RaiseBusy();
    }

    private int BeginExclusiveBusy()
    {
        _exclusiveBusy = true;
        return BeginBusy();
    }

    private void EndExclusiveBusy(int owner)
    {
        if (owner == Volatile.Read(ref _busyGeneration))
        {
            _exclusiveBusy = false;
        }

        EndBusy(owner);
    }

    private bool CanRun() => !_disposed && !_busy && _auth.HasPermission(Permission.ViewStatus);

    private void RaiseBusy()
    {
        QueryCommand.RaiseCanExecuteChanged();
        ShowAllCommand.RaiseCanExecuteChanged();
        GenerateReportCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
    }

    private void Dispatch(Action action)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(action);
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    private static DateOnly? ToDateOnly(DateTime? value) =>
        value is { } selected ? DateOnly.FromDateTime(selected) : null;

    private static string FormatStatus(int matched, int shown)
    {
        if (matched == 0)
        {
            return "共 0 条。";
        }

        if (matched > DisplayLimit)
        {
            return $"共 {matched} 条，界面最多显示最新 {DisplayLimit} 条。";
        }

        return $"共 {shown} 条。";
    }

    private static string FriendlyEmptyDay(string? message) =>
        string.IsNullOrWhiteSpace(message)
            ? "当天没有已结束的老化运行记录，无法生成报表。"
            : message;

    private static string FriendlyLockedFile(string? message) =>
        string.IsNullOrWhiteSpace(message)
            ? "日报表文件正在使用，请关闭后重试。"
            : message;

    private static void AppendRow(StringBuilder builder, params string?[] fields)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(CsvField.Escape(fields[i]));
        }

        builder.Append("\r\n");
    }
}
