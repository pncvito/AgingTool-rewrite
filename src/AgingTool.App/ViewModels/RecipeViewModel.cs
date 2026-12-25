using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 老化配置页。步骤编辑、即时校验、寻限位、老化中只读、加载放弃确认与合并保存
/// （SPEC FR-19–22、§5.5、AC-19.*、AC-21 UI 提示）。
/// </summary>
public sealed class RecipeViewModel : BindableBase, INavigationAware, IDisposable
{
    public const string DiscardUnsavedConfirmMessage =
        "当前有未保存的修改，是否放弃并重新加载配置？";

    public const string FindTravelConfirmMessage =
        "即将执行自动寻限位，轴将运动到正负限位。是否继续？";

    public const string FindAllTravelConfirmMessage =
        "即将对全部往复轴执行自动寻限位。是否继续？";

    public const string ReadOnlyBannerText = "老化进行中，配置页只读。";

    public const string UnsavedHintText = "有未保存的修改。";

    public const string UnhomedFindTravelHint = "未回零，请先回零。";

    private readonly IBurnInConfigStore _store;
    private readonly IBurnInConfigValidator _validator;
    private readonly IDebugService _debug;
    private readonly IAgingEngine _engine;
    private readonly IAuthService _auth;
    private readonly IBurnInConfigDirtyState _dirtyState;
    private readonly IMotionAdapter _motion;
    private readonly IOperationLog _operationLog;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly Action<Action> _dispatch;
    private readonly Action<AgingEngineState> _stateChangedHandler;
    private readonly Action _authChangedHandler;
    private readonly Action<MotionConnectionState> _connectionChangedHandler;

    private BurnInConfig _fileSnapshot = new();
    private bool _suppressDirty;
    private bool _listening;
    private bool _disposed;
    private bool _busy;
    private bool _findingTravel;
    private bool _findTravelStopRequested;
    private CancellationTokenSource? _findTravelCts;
    private bool _isDirty;
    private bool _isReadOnly;
    private RunMode _runMode = RunMode.Cycle;
    private int _repeatTimes = BurnInDefaults.RepeatTimes;
    private double _durationHours = BurnInDefaults.DurationHours;
    private double _accuracyTolerance = BurnInDefaults.AccuracyTolerance;
    private int _accuracySampleInterval = BurnInDefaults.AccuracySampleInterval;
    private double _findTravelSafetyDistance = DebugDefaults.FindTravelSafetyDistance;
    private double _findTravelMaxDistance = DebugDefaults.FindTravelMaxDistance;
    private string _statusText = "";
    private string _validationSummary = "";
    private string _loadMessage = "";

    public RecipeViewModel(
        IBurnInConfigStore store,
        IBurnInConfigValidator validator,
        IDebugService debug,
        IAgingEngine engine,
        IAuthService auth,
        IBurnInConfigDirtyState dirtyState,
        IMotionAdapter motion,
        IOperationLog operationLog,
        IDialogs dialogs,
        IToastService toasts)
        : this(
            store,
            validator,
            debug,
            engine,
            auth,
            dirtyState,
            motion,
            operationLog,
            dialogs,
            toasts,
            DispatchToUi)
    {
    }

    internal RecipeViewModel(
        IBurnInConfigStore store,
        IBurnInConfigValidator validator,
        IDebugService debug,
        IAgingEngine engine,
        IAuthService auth,
        IBurnInConfigDirtyState dirtyState,
        IMotionAdapter motion,
        IOperationLog operationLog,
        IDialogs dialogs,
        IToastService toasts,
        Action<Action> dispatch)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _debug = debug ?? throw new ArgumentNullException(nameof(debug));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _dirtyState = dirtyState ?? throw new ArgumentNullException(nameof(dirtyState));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _operationLog = operationLog ?? throw new ArgumentNullException(nameof(operationLog));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        SaveCommand = new DelegateCommand(ExecuteSave, CanEdit);
        LoadCommand = new DelegateCommand(ExecuteLoad, CanLoad);
        AddStepCommand = new DelegateCommand(AddStep, CanEdit);
        DeleteStepCommand = new DelegateCommand<RecipeStepViewModel>(DeleteStep, _ => CanEdit());
        MoveStepUpCommand = new DelegateCommand<RecipeStepViewModel>(MoveStepUp, CanMoveStep);
        MoveStepDownCommand = new DelegateCommand<RecipeStepViewModel>(MoveStepDown, CanMoveStep);
        FindTravelCommand = new DelegateCommand<RecipeAxisRowViewModel>(ExecuteFindTravel, CanFindTravel);
        FindAllTravelCommand = new DelegateCommand(ExecuteFindAllTravel, CanFindAllTravel);
        StopFindTravelCommand = new DelegateCommand(ExecuteStopFindTravel, CanStopFindTravel);

        _stateChangedHandler = _ => Dispatch(RefreshLockState);
        _authChangedHandler = () => Dispatch(RefreshLockState);
        _connectionChangedHandler = _ => Dispatch(RefreshHardwareOptions);

        LoadFromStore(showDialogs: false);
        RefreshLockState();
        RefreshHardwareOptions();
    }

    public string Title { get; } = "老化配置";

    public ObservableCollection<RecipeStepViewModel> Steps { get; } = [];

    public ObservableCollection<string> DocumentErrors { get; } = [];

    public ObservableCollection<string> AxisGroupOptions { get; } = [];

    public ObservableCollection<string> AxisNameOptions { get; } = [];

    public ObservableCollection<string> SpeedOptions { get; } = [];

    public ObservableCollection<string> CylinderOptions { get; } = [];

    public ObservableCollection<string> DoOptions { get; } = [];

    public ObservableCollection<string> DiOptions { get; } = [];

    public IReadOnlyList<RunModeOption> RunModeOptions { get; } =
    [
        new(RunMode.Cycle, "循环"),
        new(RunMode.Duration, "时长"),
    ];

    public IReadOnlyList<AxisLoadStatusOption> LoadStatusOptions { get; } =
    [
        new(AxisLoadStatus.NoLoad, "空载"),
        new(AxisLoadStatus.Load, "负载"),
    ];

    public IReadOnlyList<ExpectedLevelOption> ExpectedLevelOptions { get; } =
    [
        new(-1, "不判断"),
        new(0, "低电平"),
        new(1, "高电平"),
    ];

    public DelegateCommand SaveCommand { get; }

    public DelegateCommand LoadCommand { get; }

    public DelegateCommand AddStepCommand { get; }

    public DelegateCommand<RecipeStepViewModel> DeleteStepCommand { get; }

    public DelegateCommand<RecipeStepViewModel> MoveStepUpCommand { get; }

    public DelegateCommand<RecipeStepViewModel> MoveStepDownCommand { get; }

    public DelegateCommand<RecipeAxisRowViewModel> FindTravelCommand { get; }

    public DelegateCommand FindAllTravelCommand { get; }

    public DelegateCommand StopFindTravelCommand { get; }

    public bool IsActive { get; private set; }

    public bool IsListening => _listening;

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
            {
                RaisePropertyChanged(nameof(HasUnsavedHint));
            }
        }
    }

    public bool HasUnsavedHint => IsDirty;

    public bool IsReadOnly
    {
        get => _isReadOnly;
        private set
        {
            if (SetProperty(ref _isReadOnly, value))
            {
                RaisePropertyChanged(nameof(CanEditControls));
                RaisePropertyChanged(nameof(IsEditingLocked));
                RaisePropertyChanged(nameof(ShowReadOnlyBanner));
            }
        }
    }

    public bool ShowReadOnlyBanner => IsReadOnly;

    public bool CanEditControls => CanEdit();

    /// <summary>True while aging locks the page, the user cannot edit, or seek-limit is running.</summary>
    public bool IsEditingLocked => !CanEditControls;

    public bool IsFindingTravel
    {
        get => _findingTravel;
        private set
        {
            if (SetProperty(ref _findingTravel, value))
            {
                RaisePropertyChanged(nameof(CanEditControls));
                RaisePropertyChanged(nameof(IsEditingLocked));
            }
        }
    }

    public RunMode RunMode
    {
        get => _runMode;
        set
        {
            if (!_suppressDirty && !CanEdit())
            {
                return;
            }

            if (SetProperty(ref _runMode, value))
            {
                RaisePropertyChanged(nameof(IsCycleMode));
                RaisePropertyChanged(nameof(IsDurationMode));
                MarkDirty();
            }
        }
    }

    public bool IsCycleMode => RunMode == RunMode.Cycle;

    public bool IsDurationMode => RunMode == RunMode.Duration;

    public int RepeatTimes
    {
        get => _repeatTimes;
        set
        {
            if (!_suppressDirty && !CanEdit())
            {
                return;
            }

            if (SetProperty(ref _repeatTimes, value))
            {
                MarkDirty();
            }
        }
    }

    public double DurationHours
    {
        get => _durationHours;
        set
        {
            if (!_suppressDirty && !CanEdit())
            {
                return;
            }

            if (SetProperty(ref _durationHours, value))
            {
                MarkDirty();
            }
        }
    }

    public double AccuracyTolerance
    {
        get => _accuracyTolerance;
        set
        {
            if (!_suppressDirty && !CanEdit())
            {
                return;
            }

            if (SetProperty(ref _accuracyTolerance, value))
            {
                MarkDirty();
            }
        }
    }

    public int AccuracySampleInterval
    {
        get => _accuracySampleInterval;
        set
        {
            if (!_suppressDirty && !CanEdit())
            {
                return;
            }

            if (SetProperty(ref _accuracySampleInterval, value))
            {
                MarkDirty();
            }
        }
    }

    public double FindTravelSafetyDistance
    {
        get => _findTravelSafetyDistance;
        set => SetProperty(ref _findTravelSafetyDistance, value);
    }

    public double FindTravelMaxDistance
    {
        get => _findTravelMaxDistance;
        set => SetProperty(ref _findTravelMaxDistance, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ValidationSummary
    {
        get => _validationSummary;
        private set => SetProperty(ref _validationSummary, value);
    }

    public string LoadMessage
    {
        get => _loadMessage;
        private set => SetProperty(ref _loadMessage, value);
    }

    public bool HasDocumentErrors => DocumentErrors.Count > 0;

    public bool HasSteps => Steps.Count > 0;

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ThrowIfDisposed();
        StartListening();
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        RefreshLockState();
        RefreshHardwareOptions();
        RefreshValidation();
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
        StopListening();
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StopListening();
        _disposed = true;
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    public async Task SaveAsync()
    {
        if (!CanEdit())
        {
            if (IsAgingActive(_engine.State))
            {
                _dialogs.Inform(BusySaveMessage(_engine.State));
            }
            else if (!_auth.HasPermission(Permission.EditRecipe))
            {
                _dialogs.Inform("当前用户没有编辑老化配置的权限。");
            }

            return;
        }

        var config = BuildConfig();
        var validation = _validator.Validate(config);
        ApplyValidation(validation);
        if (!validation.IsValid)
        {
            RecordConfig("保存配置", "校验失败", success: false);
            StatusText = "校验失败，未保存。";
            _dialogs.Inform("配置校验失败，未保存。请查看展开的错误步骤。");
            return;
        }

        _busy = true;
        RaiseCommands();
        try
        {
            var saved = await _store.SaveAsync(config).ConfigureAwait(true);
            if (!saved.Success)
            {
                RecordConfig("保存配置", saved.Message, success: false);
                _dialogs.Inform(string.IsNullOrWhiteSpace(saved.Message) ? "保存配置失败。" : saved.Message);
                StatusText = string.IsNullOrWhiteSpace(saved.Message) ? "保存配置失败。" : saved.Message;
                return;
            }

            _fileSnapshot = CloneSnapshot(config);
            SetDirty(false);
            RecordConfig("保存配置", "BurnIn.json", success: true);
            StatusText = "配置已保存。";
            _toasts.Show("老化配置已保存。", ToastKind.Success);
        }
        catch (Exception ex)
        {
            RecordConfig("保存配置", ex.Message, success: false);
            _dialogs.Inform("保存配置失败：" + ex.Message);
            StatusText = "保存配置失败。";
        }
        finally
        {
            _busy = false;
            RefreshLockState();
        }
    }

    public void Load()
    {
        if (!CanLoad())
        {
            return;
        }

        if (IsDirty && !_dialogs.Confirm(DiscardUnsavedConfirmMessage))
        {
            return;
        }

        LoadFromStore(showDialogs: true);
    }

    public void AddStep()
    {
        if (!CanEdit())
        {
            return;
        }

        var step = new RecipeStepViewModel(MarkDirty, CanEdit)
        {
            TaskName = "步骤 " + (Steps.Count + 1),
        };
        Steps.Add(step);
        RaisePropertyChanged(nameof(HasSteps));
        MarkDirty();
        RaiseCommands();
    }

    public void DeleteStep(RecipeStepViewModel? step)
    {
        if (step is null || !CanEdit() || !Steps.Remove(step))
        {
            return;
        }

        RaisePropertyChanged(nameof(HasSteps));
        MarkDirty();
        RaiseCommands();
    }

    public void MoveStepUp(RecipeStepViewModel? step) => MoveStep(step, -1);

    public void MoveStepDown(RecipeStepViewModel? step) => MoveStep(step, 1);

    public async Task FindTravelAsync(RecipeAxisRowViewModel? row)
    {
        if (row is null || !CanFindTravel(row))
        {
            if (row is { IsSafeAxis: true })
            {
                _dialogs.Inform("安全轴不寻限位。");
            }

            return;
        }

        if (!_dialogs.Confirm(FindTravelConfirmMessage))
        {
            return;
        }

        var step = Steps.FirstOrDefault(candidate => candidate.Axes.Contains(row));
        if (step is null)
        {
            return;
        }

        await RunFindTravelAsync([new FindTravelStep(step, [row])]).ConfigureAwait(true);
    }

    public async Task FindAllTravelAsync()
    {
        if (!CanFindAllTravel())
        {
            return;
        }

        if (!_dialogs.Confirm(FindAllTravelConfirmMessage))
        {
            return;
        }

        var steps = Steps
            .Where(step => step.Enabled)
            .Select(step => new FindTravelStep(
                step,
                step.Axes.Where(row => row.Enabled && !row.IsSafeAxis && !string.IsNullOrWhiteSpace(row.AxisName)).ToList()))
            .Where(item => item.Rows.Count > 0)
            .ToList();
        if (steps.Count == 0)
        {
            _dialogs.Inform("没有可寻限位的往复轴。");
            return;
        }

        await RunFindTravelAsync(steps).ConfigureAwait(true);
    }

    public async Task StopFindTravelAsync()
    {
        if (!CanStopFindTravel())
        {
            return;
        }

        _findTravelStopRequested = true;
        _findTravelCts?.Cancel();
        try
        {
            var stopped = await _debug.StopAllMotorsAsync().ConfigureAwait(true);
            if (!stopped.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(stopped.Message) ? "停止寻限位失败。" : stopped.Message);
            }
        }
        catch (Exception ex)
        {
            _dialogs.Inform("停止寻限位失败：" + ex.Message);
        }
    }

    public BurnInConfig BuildConfig()
    {
        var config = new BurnInConfig
        {
            RepeatTimes = RepeatTimes,
            RunMode = RunMode,
            DurationHours = DurationHours,
            AccuracyTolerance = AccuracyTolerance,
            AccuracySampleInterval = AccuracySampleInterval,
            Tasks = Steps.Select(step => step.ToTask()).ToList(),
            MutexGroups = CloneMutexGroups(_fileSnapshot.MutexGroups),
            EndStep = CloneAxes(_fileSnapshot.EndStep),
            DryRun = _fileSnapshot.DryRun,
            MaxConsecutiveFailures = _fileSnapshot.MaxConsecutiveFailures,
            StopOnDiAssertFail = _fileSnapshot.StopOnDiAssertFail,
            StopOnAxisAlarm = _fileSnapshot.StopOnAxisAlarm,
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(_fileSnapshot.ExtensionData),
        };
        return config;
    }

    internal static void DispatchToUi(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            dispatcher.BeginInvoke(action);
        }
        catch (Exception)
        {
            // Dispatcher may already be shutting down.
        }
    }

    private void ExecuteSave() => _ = SaveAsync();

    private void ExecuteLoad() => Load();

    private void ExecuteFindTravel(RecipeAxisRowViewModel? row) => _ = FindTravelAsync(row);

    private void ExecuteFindAllTravel() => _ = FindAllTravelAsync();

    private void ExecuteStopFindTravel() => _ = StopFindTravelAsync();

    private bool CanEdit() =>
        !_disposed
        && !_busy
        && !_findingTravel
        && !IsAgingActive(_engine.State)
        && _auth.HasPermission(Permission.EditRecipe);

    private bool CanLoad() =>
        !_disposed
        && !_busy
        && !_findingTravel
        && !IsAgingActive(_engine.State);

    private bool CanMoveStep(RecipeStepViewModel? step) => CanEdit() && step is not null && Steps.Contains(step);

    private bool CanFindTravel(RecipeAxisRowViewModel? row) =>
        CanEdit()
        && row is { IsSafeAxis: false }
        && _auth.HasPermission(Permission.ManualDebug);

    private bool CanFindAllTravel() =>
        CanEdit() && _auth.HasPermission(Permission.ManualDebug);

    private bool CanStopFindTravel() => !_disposed && _findingTravel;

    private void MoveStep(RecipeStepViewModel? step, int offset)
    {
        if (step is null || !CanEdit())
        {
            return;
        }

        var index = Steps.IndexOf(step);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Steps.Count)
        {
            return;
        }

        Steps.Move(index, target);
        MarkDirty();
        RaiseCommands();
    }

    private sealed record FindTravelStep(RecipeStepViewModel Step, IReadOnlyList<RecipeAxisRowViewModel> Rows);

    private async Task RunFindTravelAsync(IReadOnlyList<FindTravelStep> steps)
    {
        _findTravelStopRequested = false;
        _findTravelCts?.Dispose();
        _findTravelCts = new CancellationTokenSource();
        var token = _findTravelCts.Token;
        IsFindingTravel = true;
        RaiseCommands();
        var updated = 0;
        var aborted = false;
        try
        {
            var done = new Dictionary<string, (double Min, double Max)>(StringComparer.Ordinal);
            foreach (var item in steps)
            {
                if (StopRequested(token))
                {
                    aborted = true;
                    ReportFindTravelStopped(updated);
                    break;
                }

                var pending = item.Rows.Any(row =>
                {
                    var name = row.AxisName.Trim();
                    return name.Length > 0 && !row.IsSafeAxis && !done.ContainsKey(name);
                });
                if (pending && !await MoveStepSafetyAxesAsync(item.Step, token).ConfigureAwait(true))
                {
                    aborted = true;
                    if (StopRequested(token))
                    {
                        ReportFindTravelStopped(updated);
                    }

                    break;
                }

                foreach (var row in item.Rows)
                {
                    if (StopRequested(token))
                    {
                        aborted = true;
                        ReportFindTravelStopped(updated);
                        break;
                    }

                    var axisName = row.AxisName.Trim();
                    if (axisName.Length == 0)
                    {
                        aborted = true;
                        _dialogs.Inform("轴名不能为空。");
                        StatusText = "轴名不能为空。";
                        break;
                    }

                    if (row.IsSafeAxis)
                    {
                        aborted = true;
                        _dialogs.Inform($"轴 {axisName} 是安全轴，不寻限位。");
                        break;
                    }

                    if (done.TryGetValue(axisName, out var previous))
                    {
                        ApplyTravelToMatchingRows(axisName, previous.Min, previous.Max);
                        continue;
                    }

                    if (_motion.IsConnected && !_motion.IsAxisHomed(axisName))
                    {
                        aborted = true;
                        var message = $"轴 {axisName} 未回零，请先回零。";
                        StatusText = message;
                        _dialogs.Inform(message);
                        break;
                    }

                    FindTravelResult result;
                    try
                    {
                        result = await _debug.FindAxisTravelAsync(
                                axisName,
                                FindTravelSafetyDistance,
                                FindTravelMaxDistance,
                                token)
                            .ConfigureAwait(true);
                    }
                    catch (OperationCanceledException)
                    {
                        aborted = true;
                        ReportFindTravelStopped(updated);
                        break;
                    }
                    catch (Exception ex)
                    {
                        result = FindTravelResult.Fail("寻限位失败：" + ex.Message);
                    }

                    if (StopRequested(token))
                    {
                        aborted = true;
                        if (result.Success && result.Min is not null && result.Max is not null)
                        {
                            done[axisName] = (result.Min.Value, result.Max.Value);
                            ApplyTravelToMatchingRows(axisName, result.Min.Value, result.Max.Value);
                            updated++;
                        }

                        ReportFindTravelStopped(updated);
                        break;
                    }

                    if (!result.Success || result.Min is null || result.Max is null)
                    {
                        aborted = true;
                        var message = string.IsNullOrWhiteSpace(result.Message) ? "寻限位失败。" : result.Message;
                        StatusText = message;
                        _dialogs.Inform(message);
                        break;
                    }

                    done[axisName] = (result.Min.Value, result.Max.Value);
                    ApplyTravelToMatchingRows(axisName, result.Min.Value, result.Max.Value);
                    updated++;
                }

                if (aborted)
                {
                    break;
                }
            }

            if (!aborted && updated > 0)
            {
                SetDirty(true);
                StatusText = "寻限位完成，结果尚未保存。";
                _toasts.Show("寻限位完成，结果尚未保存。", ToastKind.Warning);
            }
            else if (updated > 0)
            {
                SetDirty(true);
            }
        }
        finally
        {
            IsFindingTravel = false;
            _findTravelStopRequested = false;
            _findTravelCts?.Dispose();
            _findTravelCts = null;
            RefreshLockState();
        }
    }

    private bool StopRequested(CancellationToken token) =>
        _findTravelStopRequested || token.IsCancellationRequested;

    private void ReportFindTravelStopped(int updated)
    {
        var message = updated > 0
            ? $"寻限位已停止，已完成的 {updated} 根轴结果尚未保存。"
            : "寻限位已停止。";
        StatusText = message;
        _toasts.Show(message, ToastKind.Warning);
    }

    private async Task<bool> MoveStepSafetyAxesAsync(RecipeStepViewModel step, CancellationToken token)
    {
        foreach (var safe in step.SafeAxes.Where(axis => axis.Enabled))
        {
            if (StopRequested(token))
            {
                return false;
            }

            var axisName = safe.AxisName.Trim();
            if (axisName.Length == 0)
            {
                const string message = "安全轴轴名不能为空，已停止寻限位。";
                StatusText = message;
                _dialogs.Inform(message);
                return false;
            }

            if (_motion.IsConnected && !_motion.IsAxisHomed(axisName))
            {
                var message = $"安全轴 {axisName} 未回零，请先回零。";
                StatusText = message;
                _dialogs.Inform(message);
                return false;
            }

            OperationResult moved;
            try
            {
                moved = await _motion.MoveAbsoluteAsync(
                        axisName,
                        safe.SafePos,
                        safe.SpeedName,
                        waitForInPosition: true,
                        token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                moved = OperationResult.Fail("安全轴移动失败：" + ex.Message);
            }

            if (StopRequested(token))
            {
                return false;
            }

            if (!moved.Success)
            {
                var message = string.IsNullOrWhiteSpace(moved.Message)
                    ? $"安全轴 {axisName} 移到安全位失败。"
                    : $"安全轴 {axisName} 移到安全位失败：{moved.Message}";
                StatusText = message;
                _dialogs.Inform(message);
                return false;
            }
        }

        return true;
    }

    private void ApplyTravelToMatchingRows(string axisName, double min, double max)
    {
        _suppressDirty = true;
        try
        {
            foreach (var row in ReciprocatingAxes())
            {
                if (string.Equals(row.AxisName.Trim(), axisName, StringComparison.Ordinal))
                {
                    row.ApplyTravel(min, max);
                }
            }
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private IEnumerable<RecipeAxisRowViewModel> ReciprocatingAxes() =>
        Steps.SelectMany(step => step.Axes);

    private void LoadFromStore(bool showDialogs)
    {
        try
        {
            var loaded = _store.Load();
            ApplyConfig(loaded.Config ?? new BurnInConfig());
            LoadMessage = loaded.Status == BurnInLoadStatus.Missing
                ? "配置文件不存在，已载入默认配置。"
                : (string.IsNullOrWhiteSpace(loaded.Message) ? "已加载配置。" : loaded.Message);
            StatusText = LoadMessage;
            SetDirty(false);
            RecordConfig("加载配置", "BurnIn.json", success: true);
            if (showDialogs && loaded.Status == BurnInLoadStatus.Missing)
            {
                _toasts.Show(LoadMessage, ToastKind.Info);
            }
        }
        catch (InvalidDataException ex)
        {
            RecordConfig("加载配置", ex.Message, success: false);
            LoadMessage = string.IsNullOrWhiteSpace(ex.Message) ? "BurnIn.json 无法解析。" : ex.Message;
            StatusText = LoadMessage;
            if (showDialogs)
            {
                _dialogs.Inform(LoadMessage);
            }
        }
        catch (Exception ex)
        {
            RecordConfig("加载配置", ex.Message, success: false);
            LoadMessage = "加载配置失败：" + ex.Message;
            StatusText = LoadMessage;
            if (showDialogs)
            {
                _dialogs.Inform(LoadMessage);
            }
        }
    }

    private void ApplyConfig(BurnInConfig config)
    {
        _suppressDirty = true;
        try
        {
            _fileSnapshot = CloneSnapshot(config);
            RunMode = config.RunMode;
            RepeatTimes = config.RepeatTimes;
            DurationHours = config.DurationHours;
            AccuracyTolerance = config.AccuracyTolerance;
            AccuracySampleInterval = config.AccuracySampleInterval;
            Steps.Clear();
            foreach (var task in config.Tasks ?? [])
            {
                if (task is not null)
                {
                    Steps.Add(RecipeStepViewModel.FromTask(task, MarkDirty, CanEdit));
                }
            }

            RaisePropertyChanged(nameof(HasSteps));
            RefreshValidation();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private void MarkDirty()
    {
        if (_suppressDirty || _disposed)
        {
            return;
        }

        SetDirty(true);
        RefreshValidation();
        StatusText = UnsavedHintText;
    }

    private void SetDirty(bool isDirty)
    {
        IsDirty = isDirty;
        _dirtyState.SetDirty(isDirty);
    }

    private void RefreshValidation()
    {
        ApplyValidation(_validator.Validate(BuildConfig()));
    }

    private void ApplyValidation(BurnInValidationResult validation)
    {
        ArgumentNullException.ThrowIfNull(validation);
        DocumentErrors.Clear();
        foreach (var step in Steps)
        {
            step.SetErrors([]);
        }

        if (validation.IsValid)
        {
            ValidationSummary = "";
            RaisePropertyChanged(nameof(HasDocumentErrors));
            return;
        }

        var stepErrors = new Dictionary<int, List<string>>();
        foreach (var error in validation.Errors)
        {
            if (error.TaskIndex is { } index && index >= 0 && index < Steps.Count)
            {
                if (!stepErrors.TryGetValue(index, out var list))
                {
                    list = [];
                    stepErrors[index] = list;
                }

                list.Add(error.Message);
            }
            else
            {
                DocumentErrors.Add(error.Message);
            }
        }

        foreach (var pair in stepErrors)
        {
            Steps[pair.Key].SetErrors(pair.Value);
        }

        ValidationSummary = "校验未通过，共 " + validation.Errors.Count + " 项。";
        RaisePropertyChanged(nameof(HasDocumentErrors));
    }

    private void RefreshLockState()
    {
        if (_disposed)
        {
            return;
        }

        IsReadOnly = IsAgingActive(_engine.State) || !_auth.HasPermission(Permission.EditRecipe);
        RaisePropertyChanged(nameof(CanEditControls));
                RaisePropertyChanged(nameof(IsEditingLocked));
        foreach (var step in Steps)
        {
            step.RaiseEditCommands();
        }

        RaiseCommands();
    }

    private void RefreshHardwareOptions()
    {
        if (_disposed)
        {
            return;
        }

        ReplaceOptions(AxisGroupOptions, _motion.IsConnected ? _motion.Config.AxisGroups.Select(group => group.Name) : []);
        ReplaceOptions(AxisNameOptions, _motion.IsConnected ? _motion.Config.Axes.Select(axis => axis.Name) : []);
        ReplaceOptions(SpeedOptions, _motion.IsConnected ? _motion.Config.Speeds.Select(speed => speed.Name) : []);
        ReplaceOptions(CylinderOptions, _motion.IsConnected ? _motion.Config.Cylinders.Select(cylinder => cylinder.Name) : []);
        ReplaceOptions(DoOptions, _motion.IsConnected ? _motion.Config.DigitalOutputs.Select(output => output.Name) : []);
        ReplaceOptions(DiOptions, _motion.IsConnected ? _motion.Config.DigitalInputs.Select(input => input.Name) : []);
        RaiseCommands();
    }

    private static void ReplaceOptions(ObservableCollection<string> target, IEnumerable<string> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value) && !target.Contains(value))
            {
                target.Add(value);
            }
        }
    }

    private void StartListening()
    {
        if (_listening || _disposed)
        {
            return;
        }

        _engine.StateChanged += _stateChangedHandler;
        _auth.CurrentChanged += _authChangedHandler;
        _motion.ConnectionStateChanged += _connectionChangedHandler;
        _listening = true;
        RaisePropertyChanged(nameof(IsListening));
    }

    private void StopListening()
    {
        if (!_listening)
        {
            return;
        }

        _engine.StateChanged -= _stateChangedHandler;
        _auth.CurrentChanged -= _authChangedHandler;
        _motion.ConnectionStateChanged -= _connectionChangedHandler;
        _listening = false;
        RaisePropertyChanged(nameof(IsListening));
    }

    private void RaiseCommands()
    {
        SaveCommand.RaiseCanExecuteChanged();
        LoadCommand.RaiseCanExecuteChanged();
        AddStepCommand.RaiseCanExecuteChanged();
        DeleteStepCommand.RaiseCanExecuteChanged();
        MoveStepUpCommand.RaiseCanExecuteChanged();
        MoveStepDownCommand.RaiseCanExecuteChanged();
        FindTravelCommand.RaiseCanExecuteChanged();
        FindAllTravelCommand.RaiseCanExecuteChanged();
        StopFindTravelCommand.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(CanEditControls));
                RaisePropertyChanged(nameof(IsEditingLocked));
    }

    private void Dispatch(Action action)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(action);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private void RecordConfig(string action, string? detail, bool success)
    {
        try
        {
            _operationLog.Record(new OperationLogWrite
            {
                Category = "配置",
                Action = action,
                Detail = string.IsNullOrWhiteSpace(detail) ? action : detail,
                Success = success,
                UserName = _auth.Current?.UserName,
            });
        }
        catch (Exception)
        {
            // A failed audit write must not hide the save or load result.
        }
    }

    private static bool IsAgingActive(AgingEngineState state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;

    private static string BusySaveMessage(AgingEngineState state) => state switch
    {
        AgingEngineState.Prechecking => "老化预检中，不能保存配置。",
        AgingEngineState.Running => "老化运行中，不能保存配置。",
        AgingEngineState.Paused => "老化已暂停，不能保存配置。",
        AgingEngineState.Stopping => "老化停止中，不能保存配置。",
        _ => "老化进行中，不能保存配置。",
    };

    private static BurnInConfig CloneSnapshot(BurnInConfig source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new BurnInConfig
        {
            RepeatTimes = source.RepeatTimes,
            RunMode = source.RunMode,
            DurationHours = source.DurationHours,
            AccuracyTolerance = source.AccuracyTolerance,
            AccuracySampleInterval = source.AccuracySampleInterval,
            Tasks = (source.Tasks ?? []).Where(task => task is not null).Select(CloneTask).ToList(),
            MutexGroups = CloneMutexGroups(source.MutexGroups),
            EndStep = CloneAxes(source.EndStep),
            DryRun = source.DryRun,
            MaxConsecutiveFailures = source.MaxConsecutiveFailures,
            StopOnDiAssertFail = source.StopOnDiAssertFail,
            StopOnAxisAlarm = source.StopOnAxisAlarm,
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(source.ExtensionData),
        };
    }

    private static BurnInTask CloneTask(BurnInTask task) =>
        new()
        {
            TaskName = task.TaskName,
            Enabled = task.Enabled,
            Axes = CloneAxes(task.Axes) ?? [],
            SafeAxes = CloneAxes(task.SafeAxes) ?? [],
            Cylinders = (task.Cylinders ?? []).Where(item => item is not null).Select(item => new BurnInCylinder
            {
                CylinderName = item.CylinderName,
                Enabled = item.Enabled,
                Remark = item.Remark,
                DelayMs = item.DelayMs,
                ExtensionData = RecipeAxisRowViewModel.CloneExtension(item.ExtensionData),
            }).ToList(),
            DoSignals = (task.DoSignals ?? []).Where(item => item is not null).Select(item => new BurnInDoSignal
            {
                DoName = item.DoName,
                Enabled = item.Enabled,
                Remark = item.Remark,
                DelayMs = item.DelayMs,
                ExtensionData = RecipeAxisRowViewModel.CloneExtension(item.ExtensionData),
            }).ToList(),
            DiSignals = (task.DiSignals ?? []).Where(item => item is not null).Select(item => new BurnInDiSignal
            {
                DiName = item.DiName,
                Enabled = item.Enabled,
                Remark = item.Remark,
                SampleSeconds = item.SampleSeconds,
                MinToggleCount = item.MinToggleCount,
                ExpectedLevel = item.ExpectedLevel,
                ExtensionData = RecipeAxisRowViewModel.CloneExtension(item.ExtensionData),
            }).ToList(),
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(task.ExtensionData),
        };

    private static List<BurnInMutexGroup> CloneMutexGroups(IReadOnlyList<BurnInMutexGroup>? groups) =>
        (groups ?? []).Where(group => group is not null).Select(group => new BurnInMutexGroup
        {
            GroupName = group.GroupName,
            Axes = CloneAxes(group.Axes) ?? [],
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(group.ExtensionData),
        }).ToList();

    private static List<BurnInAxis>? CloneAxes(IReadOnlyList<BurnInAxis>? axes)
    {
        if (axes is null)
        {
            return null;
        }

        return axes.Where(axis => axis is not null).Select(axis => new BurnInAxis
        {
            AxisGroup = axis.AxisGroup,
            AxisIndex = axis.AxisIndex,
            AxisName = axis.AxisName,
            StartPos = axis.StartPos,
            EndPos = axis.EndPos,
            SafePos = axis.SafePos,
            SpeedName = axis.SpeedName,
            MutexGroup = axis.MutexGroup,
            Enabled = axis.Enabled,
            Remark = axis.Remark,
            LoadStatus = axis.LoadStatus,
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(axis.ExtensionData),
        }).ToList();
    }
}

public sealed record RunModeOption(RunMode Mode, string DisplayName);

public sealed record AxisLoadStatusOption(AxisLoadStatus Status, string DisplayName);

public sealed record ExpectedLevelOption(int Level, string DisplayName);
