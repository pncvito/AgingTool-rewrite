using System.Collections.ObjectModel;
using System.IO;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Infrastructure;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 操作日志页。筛选后查询；界面最多显示最新 1000 条；导出当前筛选的全量 CSV（SPEC FR-37、§5.7、AC-37.2）。
/// </summary>
public sealed class OperationLogViewModel : BindableBase, INavigationAware, IDisposable
{
    public const int DisplayLimit = 1000;

    public const string AllCategoriesLabel = "全部";

    private readonly IOperationLog _operationLog;
    private readonly IAuthService _auth;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly string _programDirectory;
    private readonly TimeProvider _clock;
    private readonly Action<Action> _dispatch;
    private readonly Action _authChangedHandler;
    private bool _disposed;
    private DateTime? _day;
    private string _userName = "";
    private string _category = AllCategoriesLabel;
    private string _keyword = "";
    private bool _showIntegrityWarning;
    private string _integrityMessage = "";
    private string _statusText = "";
    private string _emptyText = "没有符合条件的操作日志。";
    private bool _busy;
    private bool _exclusiveBusy;
    private int _queryGeneration;
    private int _busyGeneration;
    private int _matchedCount;

    public OperationLogViewModel(
        IOperationLog operationLog,
        IAuthService auth,
        IDialogs dialogs,
        IToastService toasts)
        : this(operationLog, auth, dialogs, toasts, AppContext.BaseDirectory, TimeProvider.System, UiDispatch.BeginInvoke)
    {
    }

    internal OperationLogViewModel(
        IOperationLog operationLog,
        IAuthService auth,
        IDialogs dialogs,
        IToastService toasts,
        string programDirectory,
        TimeProvider clock)
        : this(operationLog, auth, dialogs, toasts, programDirectory, clock, UiDispatch.BeginInvoke)
    {
    }

    internal OperationLogViewModel(
        IOperationLog operationLog,
        IAuthService auth,
        IDialogs dialogs,
        IToastService toasts,
        string programDirectory,
        TimeProvider clock,
        Action<Action> dispatch)
    {
        _operationLog = operationLog ?? throw new ArgumentNullException(nameof(operationLog));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        _programDirectory = Path.GetFullPath(programDirectory);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        _day = Today().ToDateTime(TimeOnly.MinValue);
        QueryCommand = new DelegateCommand(ExecuteQuery, CanRun);
        ExportCommand = new DelegateCommand(ExecuteExport, CanRun);
        ResetCommand = new DelegateCommand(ResetFilters, CanRun);

        _authChangedHandler = () => Dispatch(RaiseBusy);
        _auth.CurrentChanged += _authChangedHandler;
    }

    public string Title { get; } = "操作日志";

    public ObservableCollection<OperationLogRowViewModel> Entries { get; } = [];

    public IReadOnlyList<string> CategoryOptions { get; } =
    [
        AllCategoriesLabel,
        "账号",
        "告警",
        "老化",
        "配置",
        "手动调试",
        "板卡",
        "报表",
    ];

    public DelegateCommand QueryCommand { get; }

    public DelegateCommand ExportCommand { get; }

    public DelegateCommand ResetCommand { get; }

    public DateTime? Day
    {
        get => _day;
        set => SetProperty(ref _day, value);
    }

    public string UserName
    {
        get => _userName;
        set => SetProperty(ref _userName, value ?? "");
    }

    public string Category
    {
        get => _category;
        set => SetProperty(ref _category, string.IsNullOrWhiteSpace(value) ? AllCategoriesLabel : value);
    }

    public string Keyword
    {
        get => _keyword;
        set => SetProperty(ref _keyword, value ?? "");
    }

    public bool ShowIntegrityWarning
    {
        get => _showIntegrityWarning;
        private set => SetProperty(ref _showIntegrityWarning, value);
    }

    public string IntegrityMessage
    {
        get => _integrityMessage;
        private set => SetProperty(ref _integrityMessage, value);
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

    public bool IsActive { get; private set; }

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        RaiseBusy();
        if (!_busy)
        {
            _ = QueryAsync();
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
        if (_disposed || _exclusiveBusy || !_auth.HasPermission(Permission.ViewAuditLog))
        {
            return;
        }

        var generation = Interlocked.Increment(ref _queryGeneration);
        var busyOwner = BeginBusy();
        try
        {
            var result = await _operationLog.QueryAsync(BuildQuery()).ConfigureAwait(true);
            if (generation != Volatile.Read(ref _queryGeneration) || _disposed)
            {
                return;
            }

            ApplyResult(result);
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _queryGeneration) || _disposed)
            {
                return;
            }

            Entries.Clear();
            MatchedCount = 0;
            ShowIntegrityWarning = false;
            IntegrityMessage = "";
            StatusText = "";
            EmptyText = "查询操作日志失败。";
            RaisePropertyChanged(nameof(HasEntries));
            _dialogs.Inform("查询操作日志失败：" + ex.Message);
        }
        finally
        {
            EndBusy(busyOwner);
        }
    }

    /// <summary>
    /// Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).
    /// Export writes the full filtered set, not the 1000-row screen cap (AC-37.2).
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
            var query = BuildQuery();
            var suffix = _clock.GetLocalNow().ToString("yyyyMMdd_HHmmss");
            var relative = AppPaths.OperationLogExportFile(suffix);
            var path = AppPaths.Combine(_programDirectory, relative);
            var exported = await _operationLog.ExportCsvAsync(query, path).ConfigureAwait(true);
            if (!exported.Success)
            {
                RecordExport(path, success: false, exported.Message);
                _dialogs.Inform(string.IsNullOrWhiteSpace(exported.Message) ? "导出操作日志失败。" : exported.Message);
                return;
            }

            RecordExport(path, success: true, relative);
            _toasts.Show("已导出操作日志：" + relative, ToastKind.Success);
            StatusText = "已导出到 " + relative;
        }
        catch (Exception ex)
        {
            _dialogs.Inform("导出操作日志失败：" + ex.Message);
        }
        finally
        {
            EndExclusiveBusy(busyOwner);
        }
    }

    internal AuditQuery BuildQuery()
    {
        DateOnly? day = Day is { } selected
            ? DateOnly.FromDateTime(selected)
            : null;
        var category = string.IsNullOrWhiteSpace(Category) ||
            string.Equals(Category, AllCategoriesLabel, StringComparison.Ordinal)
            ? null
            : Category.Trim();
        return new AuditQuery
        {
            Day = day,
            UserName = string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim(),
            Category = category,
            Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
        };
    }

    private void ExecuteQuery() => _ = QueryAsync();

    private void ExecuteExport() => _ = ExportAsync();

    private void ResetFilters()
    {
        if (!CanRun())
        {
            return;
        }

        Day = Today().ToDateTime(TimeOnly.MinValue);
        UserName = "";
        Category = AllCategoriesLabel;
        Keyword = "";
        _ = QueryAsync();
    }

    private void ApplyResult(AuditQueryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        MatchedCount = result.Entries.Count;
        Entries.Clear();
        foreach (var entry in result.Entries.Take(DisplayLimit))
        {
            Entries.Add(new OperationLogRowViewModel(entry));
        }

        ShowIntegrityWarning = !result.Integrity.Intact;
        IntegrityMessage = result.Integrity.Intact
            ? ""
            : (string.IsNullOrWhiteSpace(result.Integrity.Message)
                ? "检测到操作日志被篡改或记录缺失。"
                : result.Integrity.Message);
        StatusText = FormatStatus(MatchedCount, Entries.Count);
        EmptyText = "没有符合条件的操作日志。";
        RaisePropertyChanged(nameof(HasEntries));
    }

    private void RecordExport(string path, bool success, string? detail)
    {
        try
        {
            _operationLog.Record(new OperationLogWrite
            {
                Category = "报表",
                Action = "导出操作日志",
                Detail = string.IsNullOrWhiteSpace(detail) ? path : detail,
                Success = success,
                UserName = _auth.Current?.UserName,
            });
        }
        catch (Exception)
        {
            // Export already finished; a failed audit write must not hide the CSV result.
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

    private bool CanRun() => !_disposed && !_busy && _auth.HasPermission(Permission.ViewAuditLog);

    private void RaiseBusy()
    {
        QueryCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
        ResetCommand.RaiseCanExecuteChanged();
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
}
