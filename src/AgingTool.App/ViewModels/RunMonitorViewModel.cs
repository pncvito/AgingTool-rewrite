using System.Collections.ObjectModel;
using System.Globalization;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Contracts.Report;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 运行监控页。开始/停止/回零、看板、1000 行日志、按页刷新坐标、线体工站（SPEC FR-09–13、§5.3）。
/// 界面没有暂停按钮，也没有软件急停按钮。
/// </summary>
public sealed class RunMonitorViewModel : BindableBase, INavigationAware, IDisposable
{
    public const int LogLimit = AgingLimits.RunLogUiLimit;

    public const string DirtyConfigConfirmMessage =
        "老化配置有未保存的修改。是否使用上次已保存的配置开始老化？";

    public const string HomingGuideConfirmMessage =
        "存在未回零的老化轴，是否先执行老化轴回零？回零成功后将自动开始老化。";

    private readonly IAgingEngine _engine;
    private readonly IMotionAdapter _motion;
    private readonly IBurnInReportService _reports;
    private readonly IAuthService _auth;
    private readonly IBurnInConfigStore _configStore;
    private readonly IBurnInConfigDirtyState _dirtyState;
    private readonly IEventAggregator _events;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly ICoordinateRefreshTimer _coordinateTimer;
    private readonly Action<Action> _dispatch;
    private readonly List<SubscriptionToken> _subscriptions = [];
    private readonly Action<AgingEngineState> _stateChangedHandler;
    private readonly Action<MotionConnectionState> _connectionChangedHandler;
    private readonly Action _authChangedHandler;
    private readonly EventHandler _coordinateTickHandler;

    private bool _busy;
    private bool _homing;
    private bool _disposed;
    private int _coordinateRefreshBusy;
    private int _coordinateRefreshGeneration;
    private int _coordinateRefreshPending;
    private Task _coordinateRefresh = Task.CompletedTask;
    private string _savedLineStation = "";
    private string _lineStation = "";
    private string _stateText = "空闲";
    private string _cycleText = "—";
    private string _elapsedText = "00:00:00";
    private string _remainingText = "—";
    private string _messageText = "";
    private string _machineId = "—";
    private string _machineModel = "—";
    private string _controllerType = "—";
    private string _connectionText = "未连接";
    private double _progressPercent;
    private string _progressKind = "Idle";
    private long _passCount;
    private long _failCount;
    private long _alarmCount;
    private long _axisCycles;
    private long _cylinderActions;
    private long _doToggles;
    private long _diEvents;
    private long _accuracyFails;
    private bool _isDryRun;

    public RunMonitorViewModel(
        IAgingEngine engine,
        IMotionAdapter motion,
        IBurnInReportService reports,
        IAuthService auth,
        IBurnInConfigStore configStore,
        IBurnInConfigDirtyState dirtyState,
        IEventAggregator events,
        IDialogs dialogs,
        IToastService toasts,
        ICoordinateRefreshTimer coordinateTimer)
        : this(
            engine,
            motion,
            reports,
            auth,
            configStore,
            dirtyState,
            events,
            dialogs,
            toasts,
            coordinateTimer,
            UiDispatch.BeginInvoke)
    {
    }

    internal RunMonitorViewModel(
        IAgingEngine engine,
        IMotionAdapter motion,
        IBurnInReportService reports,
        IAuthService auth,
        IBurnInConfigStore configStore,
        IBurnInConfigDirtyState dirtyState,
        IEventAggregator events,
        IDialogs dialogs,
        IToastService toasts,
        ICoordinateRefreshTimer coordinateTimer,
        Action<Action> dispatch)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _reports = reports ?? throw new ArgumentNullException(nameof(reports));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        _dirtyState = dirtyState ?? throw new ArgumentNullException(nameof(dirtyState));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _coordinateTimer = coordinateTimer ?? throw new ArgumentNullException(nameof(coordinateTimer));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        StartCommand = new DelegateCommand(ExecuteStart, CanStart);
        StopCommand = new DelegateCommand(ExecuteStop, CanStop);
        HomeCommand = new DelegateCommand(ExecuteHome, CanHome);
        SaveLineStationCommand = new DelegateCommand(ExecuteSaveLineStation, CanEditLineStation);

        _stateChangedHandler = _ => Dispatch(RefreshLiveState);
        _connectionChangedHandler = _ => Dispatch(OnConnectionChanged);
        _authChangedHandler = () => Dispatch(OnAuthChanged);
        _coordinateTickHandler = (_, _) => RefreshCoordinates();

        _engine.StateChanged += _stateChangedHandler;
        _motion.ConnectionStateChanged += _connectionChangedHandler;
        _auth.CurrentChanged += _authChangedHandler;
        _coordinateTimer.Tick += _coordinateTickHandler;

        SubscribeUi<AgingRunUpdatedEvent>(OnRunUpdated);
        SubscribeUi<RunEvent>(OnRunLog);
        SubscribeUi<AgingSessionFinishedEvent>(OnSessionFinished);

        LoadSavedLineStation();
        RefreshLiveState();
        RefreshMachineInfo();
        RefreshDryRun();
    }

    public string Title { get; } = "运行监控";

    public ObservableCollection<RunLogRowViewModel> Logs { get; } = [];

    public ObservableCollection<AxisCoordinateRowViewModel> Axes { get; } = [];

    public DelegateCommand StartCommand { get; }

    public DelegateCommand StopCommand { get; }

    public DelegateCommand HomeCommand { get; }

    public DelegateCommand SaveLineStationCommand { get; }

    public bool IsActive { get; private set; }

    public bool IsCoordinatePolling { get; private set; }

    public int CoordinateRefreshCount { get; private set; }

    internal Task CoordinateRefresh
    {
        get => _coordinateRefresh;
        private set => _coordinateRefresh = value;
    }

    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    public string CycleText
    {
        get => _cycleText;
        private set => SetProperty(ref _cycleText, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        private set => SetProperty(ref _elapsedText, value);
    }

    public string RemainingText
    {
        get => _remainingText;
        private set => SetProperty(ref _remainingText, value);
    }

    public string MessageText
    {
        get => _messageText;
        private set => SetProperty(ref _messageText, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        private set => SetProperty(ref _progressPercent, value);
    }

    /// <summary>Running, Faulted, or Idle. The view maps this to the progress-bar color.</summary>
    public string ProgressKind
    {
        get => _progressKind;
        private set => SetProperty(ref _progressKind, value);
    }

    public long PassCount
    {
        get => _passCount;
        private set => SetProperty(ref _passCount, value);
    }

    public long FailCount
    {
        get => _failCount;
        private set => SetProperty(ref _failCount, value);
    }

    public long AlarmCount
    {
        get => _alarmCount;
        private set => SetProperty(ref _alarmCount, value);
    }

    public long AxisCycles
    {
        get => _axisCycles;
        private set => SetProperty(ref _axisCycles, value);
    }

    public long CylinderActions
    {
        get => _cylinderActions;
        private set => SetProperty(ref _cylinderActions, value);
    }

    public long DoToggles
    {
        get => _doToggles;
        private set => SetProperty(ref _doToggles, value);
    }

    public long DiEvents
    {
        get => _diEvents;
        private set => SetProperty(ref _diEvents, value);
    }

    public long AccuracyFails
    {
        get => _accuracyFails;
        private set => SetProperty(ref _accuracyFails, value);
    }

    public bool IsDryRun
    {
        get => _isDryRun;
        private set => SetProperty(ref _isDryRun, value);
    }

    public string MachineId
    {
        get => _machineId;
        private set => SetProperty(ref _machineId, value);
    }

    public string MachineModel
    {
        get => _machineModel;
        private set => SetProperty(ref _machineModel, value);
    }

    public string ControllerType
    {
        get => _controllerType;
        private set => SetProperty(ref _controllerType, value);
    }

    public string ConnectionText
    {
        get => _connectionText;
        private set => SetProperty(ref _connectionText, value);
    }

    public string LineStation
    {
        get => _lineStation;
        set => SetProperty(ref _lineStation, value ?? "");
    }

    public bool IsLineStationReadOnly => !CanEditLineStation();

    public bool HasLogs => Logs.Count > 0;

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ThrowIfDisposed();
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        RefreshLiveState();
        RefreshMachineInfo();
        RefreshDryRun();
        LoadSavedLineStation();
        StartCoordinatePolling();
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext) => StopCoordinatePolling();

    /// <summary>Resume coordinate polling after the view reloads if the page is still active.</summary>
    public void OnViewLoaded()
    {
        if (_disposed || !IsActive)
        {
            return;
        }

        StartCoordinatePolling();
    }

    /// <summary>Stop coordinate polling when the view leaves the visual tree, including window close.</summary>
    public void OnViewUnloaded()
    {
        if (_disposed)
        {
            return;
        }

        PauseCoordinatePolling();
    }

    /// <summary>
    /// Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).
    /// </summary>
    public async Task StartAsync()
    {
        if (!CanStart())
        {
            if (!_auth.HasPermission(Permission.StartAging))
            {
                _dialogs.Inform("当前用户没有开始老化的权限。");
            }
            else if (!_motion.IsConnected)
            {
                _dialogs.Inform("板卡未连接，不能开始老化。");
            }

            return;
        }

        if (_dirtyState.IsDirty && !_dialogs.Confirm(DirtyConfigConfirmMessage))
        {
            return;
        }

        _busy = true;
        RaiseCommands();
        try
        {
            RefreshDryRun();
            if (!await TryGuideHomingAsync().ConfigureAwait(true))
            {
                return;
            }

            var started = await _engine.StartAsync().ConfigureAwait(true);
            RefreshLiveState();
            if (!started.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(started.Message) ? "开始老化失败。" : started.Message);
                return;
            }

            _toasts.Show("已开始老化。", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _dialogs.Inform("开始老化失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RefreshLiveState();
        }
    }

    public async Task StopAsync()
    {
        if (!CanStop())
        {
            return;
        }

        _busy = true;
        RaiseCommands();
        try
        {
            var stopped = await _engine.StopAsync().ConfigureAwait(true);
            RefreshLiveState();
            if (!stopped.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(stopped.Message) ? "停止老化失败。" : stopped.Message);
                return;
            }

            _toasts.Show(_homing ? "已停止回零。" : "已停止老化。", ToastKind.Info);
        }
        catch (Exception ex)
        {
            _dialogs.Inform("停止失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RefreshLiveState();
        }
    }

    public async Task HomeAsync()
    {
        if (!CanHome())
        {
            if (!_motion.IsConnected)
            {
                _dialogs.Inform("板卡未连接，不能回零。");
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(_motion.SafetyConfigWarning))
        {
            _dialogs.Inform(_motion.SafetyConfigWarning);
            return;
        }

        _busy = true;
        _homing = true;
        RaiseCommands();
        try
        {
            var homed = await _engine.HomeAgingAxesAsync().ConfigureAwait(true);
            if (!homed.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(homed.Message) ? "老化轴回零失败。" : homed.Message);
                return;
            }

            _toasts.Show("老化轴回零完成。", ToastKind.Success);
            if (IsCoordinatePolling)
            {
                RefreshCoordinates();
            }
        }
        catch (Exception ex)
        {
            _dialogs.Inform("老化轴回零失败：" + ex.Message);
        }
        finally
        {
            _homing = false;
            _busy = false;
            RefreshLiveState();
        }
    }

    public async Task SaveLineStationAsync()
    {
        if (!CanEditLineStation())
        {
            RollbackLineStation();
            RaisePropertyChanged(nameof(IsLineStationReadOnly));
            return;
        }

        var value = LineStation ?? "";
        if (string.Equals(value.Trim(), _savedLineStation.Trim(), StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var saved = await _reports.SaveLineStationAsync(value).ConfigureAwait(true);
            if (!saved.Success)
            {
                RollbackLineStation();
                _dialogs.Inform(string.IsNullOrWhiteSpace(saved.Message) ? "保存线体工站失败。" : saved.Message);
                return;
            }

            _savedLineStation = _reports.LineStation;
            SetLineStationSilent(_savedLineStation);
        }
        catch (Exception ex)
        {
            RollbackLineStation();
            _dialogs.Inform("保存线体工站失败：" + ex.Message);
        }
    }

    public void RefreshCoordinates()
    {
        if (!IsCoordinatePolling || _disposed)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _coordinateRefreshBusy, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _coordinateRefreshPending, 1);
            return;
        }

        Interlocked.Exchange(ref _coordinateRefreshPending, 0);

        CoordinateRefreshCount++;
        RaisePropertyChanged(nameof(CoordinateRefreshCount));
        var generation = Volatile.Read(ref _coordinateRefreshGeneration);
        CoordinateRefresh = RefreshCoordinatesAsync(generation);
    }

    private async Task RefreshCoordinatesAsync(int generation)
    {
        try
        {
            if (!_motion.IsConnected)
            {
                Dispatch(() =>
                {
                    if (CanApplyCoordinateRefresh(generation))
                    {
                        Axes.Clear();
                    }
                });
                return;
            }

            IReadOnlyList<AxisStatus> statuses;
            try
            {
                statuses = await Task.Run(() => _motion.ReadAxisStatuses()).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            Dispatch(() => ApplyCoordinateStatuses(generation, statuses));
        }
        finally
        {
            Interlocked.Exchange(ref _coordinateRefreshBusy, 0);
            if (Interlocked.Exchange(ref _coordinateRefreshPending, 0) == 1
                && IsCoordinatePolling
                && !_disposed)
            {
                Dispatch(RefreshCoordinates);
            }
        }
    }

    private bool CanApplyCoordinateRefresh(int generation) =>
        !_disposed && IsCoordinatePolling && generation == Volatile.Read(ref _coordinateRefreshGeneration);

    private void ApplyCoordinateStatuses(int generation, IReadOnlyList<AxisStatus> statuses)
    {
        if (!CanApplyCoordinateRefresh(generation))
        {
            return;
        }

        var agingAxes = AgingAxisNames();
        var visible = agingAxes.Count == 0
            ? statuses
            : statuses.Where(status => agingAxes.Contains(status.Name)).ToList();

        var remaining = Axes.ToDictionary(row => row.Name, StringComparer.Ordinal);
        foreach (var status in visible)
        {
            if (!remaining.Remove(status.Name, out var row))
            {
                row = new AxisCoordinateRowViewModel(status.Name);
                Axes.Add(row);
            }

            row.Apply(status);
        }

        foreach (var stale in remaining.Values)
        {
            Axes.Remove(stale);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _coordinateRefreshGeneration);
        StopCoordinatePolling();
        _coordinateTimer.Tick -= _coordinateTickHandler;
        _engine.StateChanged -= _stateChangedHandler;
        _motion.ConnectionStateChanged -= _connectionChangedHandler;
        _auth.CurrentChanged -= _authChangedHandler;
        foreach (var token in _subscriptions)
        {
            token.Dispose();
        }

        _subscriptions.Clear();
    }

    internal void AppendLog(RunEvent entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Logs.Add(new RunLogRowViewModel(entry));
        while (Logs.Count > LogLimit)
        {
            Logs.RemoveAt(0);
        }

        RaisePropertyChanged(nameof(HasLogs));
    }

    private void ExecuteStart() => _ = StartAsync();

    private void ExecuteStop() => _ = StopAsync();

    private void ExecuteHome() => _ = HomeAsync();

    private void ExecuteSaveLineStation() => _ = SaveLineStationAsync();

    private bool CanStart() =>
        !_disposed
        && !_busy
        && !_homing
        && IsStartableState(_engine.State)
        && _motion.IsConnected
        && _auth.HasPermission(Permission.StartAging);

    private bool CanStop() =>
        !_disposed
        && _auth.Current is not null
        && (_homing || IsAgingActive(_engine.State));

    private bool CanHome() =>
        !_disposed
        && !_busy
        && !_homing
        && IsStartableState(_engine.State)
        && _motion.IsConnected
        && _auth.HasPermission(Permission.StartAging);

    private bool CanEditLineStation()
    {
        if (_disposed || IsAgingActive(_engine.State) || _homing)
        {
            return false;
        }

        // SPEC §2: every logged-in role, including Operator, may edit line/station when not aging.
        return _auth.HasPermission(Permission.ViewStatus);
    }

    private async Task<bool> TryGuideHomingAsync()
    {
        if (IsDryRun || !string.IsNullOrWhiteSpace(_motion.SafetyConfigWarning))
        {
            return true;
        }

        if (!HasUnhomedAgingAxes())
        {
            return true;
        }

        if (!_dialogs.Confirm(HomingGuideConfirmMessage))
        {
            return false;
        }

        _homing = true;
        RaiseCommands();
        try
        {
            var homed = await _engine.HomeAgingAxesAsync().ConfigureAwait(true);
            if (!homed.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(homed.Message) ? "老化轴回零失败。" : homed.Message);
                return false;
            }

            return true;
        }
        finally
        {
            _homing = false;
            RaiseCommands();
        }
    }

    private bool HasUnhomedAgingAxes()
    {
        if (!_motion.IsConnected)
        {
            return false;
        }

        foreach (var axis in _motion.Config.Axes)
        {
            if (axis.HomeOrder is >= 1 and <= 4 && !_motion.IsAxisHomed(axis.Name))
            {
                return true;
            }
        }

        return false;
    }

    private HashSet<string> AgingAxisNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!_motion.IsConnected)
        {
            return names;
        }

        foreach (var axis in _motion.Config.Axes)
        {
            if (axis.HomeOrder is >= 1 and <= 4)
            {
                names.Add(axis.Name);
            }
        }

        return names;
    }

    private void OnRunUpdated(AgingRunUpdatedEvent payload)
    {
        if (payload?.Run is null)
        {
            return;
        }

        ApplyRun(payload.Run);
        RaiseCommands();
    }

    private void OnRunLog(RunEvent entry)
    {
        if (entry is null)
        {
            return;
        }

        AppendLog(entry);
    }

    private void OnSessionFinished(AgingSessionFinishedEvent payload)
    {
        if (payload?.Session is null)
        {
            return;
        }

        IsDryRun = payload.Session.DryRun || IsDryRun;
        RefreshLiveState();
    }

    private void RefreshLiveState()
    {
        ApplyRun(_engine.Current);
        ConnectionText = ConnectionLabel(_motion.ConnectionState);
        RaisePropertyChanged(nameof(IsLineStationReadOnly));
        RaiseCommands();
    }

    private void ApplyRun(AgingRunData run)
    {
        ArgumentNullException.ThrowIfNull(run);
        StateText = FormatState(run.State);
        CycleText = FormatCycle(run);
        ElapsedText = FormatDuration(run.Elapsed);
        RemainingText = run.EstimatedRemaining is { } remaining ? FormatDuration(remaining) : "—";
        MessageText = run.Message ?? "";
        ProgressPercent = Math.Clamp(run.Progress, 0, 1) * 100;
        ProgressKind = run.State switch
        {
            AgingEngineState.Running => "Running",
            AgingEngineState.Faulted => "Faulted",
            _ => "Idle",
        };

        var stats = run.Stats ?? new AgingRunStats();
        AxisCycles = stats.AxisCycles;
        CylinderActions = stats.CylinderActions;
        DoToggles = stats.DoToggles;
        DiEvents = stats.DiEvents;
        AlarmCount = stats.AlarmCount;
        AccuracyFails = stats.AccuracyFails;
        PassCount = Math.Max(0, stats.AccuracyChecks - stats.AccuracyFails);
        FailCount = stats.AccuracyFails + stats.DiAssertFails;
        if (!string.IsNullOrWhiteSpace(run.LineStation) && IsAgingActive(run.State))
        {
            SetLineStationSilent(run.LineStation);
        }
    }

    private void OnConnectionChanged()
    {
        RefreshMachineInfo();
        RefreshLiveState();
        if (IsCoordinatePolling)
        {
            RefreshCoordinates();
        }
    }

    private void OnAuthChanged()
    {
        RaisePropertyChanged(nameof(IsLineStationReadOnly));
        RaiseCommands();
        SaveLineStationCommand.RaiseCanExecuteChanged();
    }

    private void RefreshMachineInfo()
    {
        ConnectionText = ConnectionLabel(_motion.ConnectionState);
        if (!_motion.IsConnected)
        {
            MachineId = "—";
            MachineModel = "—";
            ControllerType = "—";
            return;
        }

        var machine = _motion.Config.Machine;
        MachineId = string.IsNullOrWhiteSpace(machine.MachineId) ? "—" : machine.MachineId;
        MachineModel = string.IsNullOrWhiteSpace(machine.Model) ? "—" : machine.Model;
        ControllerType = string.IsNullOrWhiteSpace(machine.ControllerType) ? "—" : machine.ControllerType;
    }

    private void RefreshDryRun()
    {
        try
        {
            IsDryRun = _configStore.Load().Config.DryRun;
        }
        catch (Exception)
        {
            IsDryRun = false;
        }
    }

    private void LoadSavedLineStation()
    {
        _savedLineStation = _reports.LineStation ?? "";
        SetLineStationSilent(_savedLineStation);
        RaisePropertyChanged(nameof(IsLineStationReadOnly));
    }

    private void RollbackLineStation() => SetLineStationSilent(_savedLineStation);

    private void SetLineStationSilent(string value) => LineStation = value ?? "";

    private void StartCoordinatePolling()
    {
        IsCoordinatePolling = true;
        RaisePropertyChanged(nameof(IsCoordinatePolling));
        RefreshCoordinates();
        _coordinateTimer.Start();
    }

    private void PauseCoordinatePolling()
    {
        _coordinateTimer.Stop();
        Interlocked.Increment(ref _coordinateRefreshGeneration);
        IsCoordinatePolling = false;
        RaisePropertyChanged(nameof(IsCoordinatePolling));
    }

    private void StopCoordinatePolling()
    {
        PauseCoordinatePolling();
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
    }

    private void SubscribeUi<TPayload>(Action<TPayload> handler)
    {
        var token = _events.GetEvent<PubSubEvent<TPayload>>().Subscribe(
            handler,
            ThreadOption.UIThread,
            keepSubscriberReferenceAlive: true);
        _subscriptions.Add(token);
    }

    private void RaiseCommands()
    {
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        HomeCommand.RaiseCanExecuteChanged();
        SaveLineStationCommand.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(IsLineStationReadOnly));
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

    private static bool IsStartableState(AgingEngineState state) =>
        state is AgingEngineState.Idle or AgingEngineState.Stopped or AgingEngineState.Faulted;

    private static bool IsAgingActive(AgingEngineState state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;

    private static string FormatState(AgingEngineState state) => state switch
    {
        AgingEngineState.Idle => "空闲",
        AgingEngineState.Prechecking => "预检中",
        AgingEngineState.Running => "运行中",
        AgingEngineState.Paused => "已暂停",
        AgingEngineState.Stopping => "停止中",
        AgingEngineState.Stopped => "已停止",
        AgingEngineState.Faulted => "故障",
        _ => state.ToString(),
    };

    private static string FormatCycle(AgingRunData run)
    {
        if (run.RunMode == RunMode.Duration)
        {
            var planned = run.PlannedDurationHours is { } hours
                ? hours.ToString("0.###", CultureInfo.InvariantCulture) + " h"
                : "—";
            return FormatDuration(run.Elapsed) + " / " + planned;
        }

        var target = run.PlannedCycles is { } cycles ? cycles.ToString(CultureInfo.InvariantCulture) : "—";
        return run.CompletedCycles.ToString(CultureInfo.InvariantCulture) + " / " + target;
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
        {
            value = TimeSpan.Zero;
        }

        if (value.TotalHours >= 24)
        {
            var hours = (int)Math.Floor(value.TotalHours);
            return hours.ToString(CultureInfo.InvariantCulture)
                + ":"
                + value.Minutes.ToString("D2", CultureInfo.InvariantCulture)
                + ":"
                + value.Seconds.ToString("D2", CultureInfo.InvariantCulture);
        }

        return value.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    }

    private static string ConnectionLabel(MotionConnectionState state) => state switch
    {
        MotionConnectionState.Connected => "已连接",
        MotionConnectionState.Connecting => "连接中",
        MotionConnectionState.Resetting => "复位中",
        MotionConnectionState.Failed => "连接失败",
        _ => "未连接",
    };

}
