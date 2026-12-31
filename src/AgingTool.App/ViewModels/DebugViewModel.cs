using System.Collections.ObjectModel;
using System.Globalization;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 手动调试页。四区同屏：轴组与工具栏、轴状态、Jog/相对/绝对与控制手柄、气缸与 DI/DO。
/// 页面可见时约 0.2s 刷新，离开停止（SPEC FR-23–25、§5.4、AC-23.*）。
/// 界面没有暂停按钮，也没有软件急停按钮。
/// </summary>
public sealed class DebugViewModel : BindableBase, INavigationAware, IDisposable
{
    public const string OperatorDeniedMessage = "当前用户没有手动调试权限。";

    public const string SoftTravelUnreadableMessage = "软行程文件损坏或不可读，不能下发相对或绝对运动。";

    public const string SetZeroNotAbsoluteMessage = "非绝对值编码器轴不能设零点。";

    public const string SelectAxisMessage = "请先选择一个轴。";

    public const string InvalidSpeedMessage = "速度必须大于 0。";

    public const string InvalidDistanceMessage = "相对距离无效。";

    public const string InvalidPositionMessage = "绝对位置无效。";

    public static string SoftTravelConfirmMessage(string axisName, double target) =>
        "轴 " + axisName + " 的目标位置 "
        + target.ToString("0.###", CultureInfo.InvariantCulture)
        + " 超出软行程。是否继续运动？";

    public static string SetZeroConfirmMessage(string axisName) =>
        "确定将轴 " + axisName + " 设为零点？";

    public static string PersistAxisJsonConfirmMessage(string axisName) =>
        "是否将轴 " + axisName + " 的零点写回 Axis.Json？写入前会在硬件配置目录 Backup 中备份。";

    private readonly IDebugService _debug;
    private readonly IMotionAdapter _motion;
    private readonly IAuthService _auth;
    private readonly IDialogs _dialogs;
    private readonly IToastService _toasts;
    private readonly ICoordinateRefreshTimer _refreshTimer;
    private readonly Action<Action> _dispatch;
    private readonly Action<MotionConnectionState> _connectionChangedHandler;
    private readonly Action _authChangedHandler;
    private readonly EventHandler _refreshTickHandler;

    private bool _disposed;
    private bool _busy;
    private int _liveRefreshBusy;
    private int _liveRefreshGeneration;
    private int _liveRefreshPending;
    private Task _liveRefresh = Task.CompletedTask;
    private bool _issuingMove;
    private string? _joggingAxis;
    private int _jogToken;
    private bool _jogStarting;
    private Task _jogSequence = Task.CompletedTask;
    private string _selectedGroupName = "";
    private string _selectedSpeedName = "";
    private string _speedValueText = "10";
    private string _relativeDistanceText = "1";
    private string _absolutePositionText = "0";
    private string _gateMessage = "";
    private string _connectionText = "未连接";
    private string _statusText = "";
    private bool _speedLimited;
    private bool _motionAllowed;
    private bool _outputAllowed;
    private bool _isJogMode = true;
    private bool _isRelativeMode;
    private bool _isAbsoluteMode;
    private DebugAxisRowViewModel? _selectedAxis;

    public DebugViewModel(
        IDebugService debug,
        IMotionAdapter motion,
        IAuthService auth,
        IDialogs dialogs,
        IToastService toasts,
        ICoordinateRefreshTimer refreshTimer)
        : this(debug, motion, auth, dialogs, toasts, refreshTimer, UiDispatch.BeginInvoke)
    {
    }

    internal DebugViewModel(
        IDebugService debug,
        IMotionAdapter motion,
        IAuthService auth,
        IDialogs dialogs,
        IToastService toasts,
        ICoordinateRefreshTimer refreshTimer,
        Action<Action> dispatch)
    {
        _debug = debug ?? throw new ArgumentNullException(nameof(debug));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _refreshTimer = refreshTimer ?? throw new ArgumentNullException(nameof(refreshTimer));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        StopAllCommand = new DelegateCommand(ExecuteStopAll, CanStop);
        ClearAllFaultsCommand = new DelegateCommand(ExecuteClearAllFaults, CanClearFaults);
        RefreshCommand = new DelegateCommand(ExecuteRefresh, CanRefresh);
        HomeCommand = new DelegateCommand<DebugAxisRowViewModel>(ExecuteHome, CanAxisMotion);
        SetZeroCommand = new DelegateCommand<DebugAxisRowViewModel>(ExecuteSetZero, CanSetZero);
        ClearFaultCommand = new DelegateCommand<DebugAxisRowViewModel>(ExecuteClearFault, CanAxisMotion);
        EnableCommand = new DelegateCommand<DebugAxisRowViewModel>(ExecuteEnable, CanAxisMotion);
        FindTravelCommand = new DelegateCommand<DebugAxisRowViewModel>(ExecuteFindTravel, CanFindTravel);
        HandleMoveCommand = new DelegateCommand<DebugHandleButtonViewModel>(ExecuteHandleMove, CanHandleMove);
        CylinderExtendCommand = new DelegateCommand<DebugCylinderCardViewModel>(ExecuteCylinderExtend, CanCylinder);
        CylinderRetractCommand = new DelegateCommand<DebugCylinderCardViewModel>(ExecuteCylinderRetract, CanCylinder);
        CylinderActCommand = new DelegateCommand<DebugCylinderCardViewModel>(ExecuteCylinderAct, CanCylinder);
        ToggleOutputCommand = new DelegateCommand<DebugIoRowViewModel>(ExecuteToggleOutput, CanToggleOutput);

        _connectionChangedHandler = _ => Dispatch(OnConnectionChanged);
        _authChangedHandler = () => Dispatch(OnAuthChanged);
        _refreshTickHandler = (_, _) =>
        {
            if (IsPolling)
            {
                RefreshLive();
            }
        };

        _motion.ConnectionStateChanged += _connectionChangedHandler;
        _auth.CurrentChanged += _authChangedHandler;
        _refreshTimer.Tick += _refreshTickHandler;

        RebuildFromConfig();
        RefreshGate();
        RefreshConnectionText();
    }

    public string Title { get; } = "手动调试";

    public ObservableCollection<string> AxisGroups { get; } = [];

    public ObservableCollection<string> SpeedNames { get; } = [];

    public ObservableCollection<DebugAxisRowViewModel> Axes { get; } = [];

    public ObservableCollection<DebugHandleButtonViewModel> HandleButtons { get; } = [];

    public ObservableCollection<DebugCylinderCardViewModel> Cylinders { get; } = [];

    public ObservableCollection<DebugIoRowViewModel> Inputs { get; } = [];

    public ObservableCollection<DebugIoRowViewModel> Outputs { get; } = [];

    public DelegateCommand StopAllCommand { get; }

    public DelegateCommand ClearAllFaultsCommand { get; }

    public DelegateCommand RefreshCommand { get; }

    public DelegateCommand<DebugAxisRowViewModel> HomeCommand { get; }

    public DelegateCommand<DebugAxisRowViewModel> SetZeroCommand { get; }

    public DelegateCommand<DebugAxisRowViewModel> ClearFaultCommand { get; }

    public DelegateCommand<DebugAxisRowViewModel> EnableCommand { get; }

    public DelegateCommand<DebugAxisRowViewModel> FindTravelCommand { get; }

    public DelegateCommand<DebugHandleButtonViewModel> HandleMoveCommand { get; }

    public DelegateCommand<DebugCylinderCardViewModel> CylinderExtendCommand { get; }

    public DelegateCommand<DebugCylinderCardViewModel> CylinderRetractCommand { get; }

    public DelegateCommand<DebugCylinderCardViewModel> CylinderActCommand { get; }

    public DelegateCommand<DebugIoRowViewModel> ToggleOutputCommand { get; }

    public bool IsActive { get; private set; }

    public bool IsPolling { get; private set; }

    internal Task LiveRefresh => _liveRefresh;

    public int RefreshCount { get; private set; }

    public bool HasManualDebugPermission => _auth.HasPermission(Permission.ManualDebug);

    public bool CanOperate => HasManualDebugPermission && !_disposed;

    public string SelectedGroupName
    {
        get => _selectedGroupName;
        set
        {
            if (SetProperty(ref _selectedGroupName, value ?? ""))
            {
                RebuildAxesAndHandle();
                RefreshLive();
            }
        }
    }

    public DebugAxisRowViewModel? SelectedAxis
    {
        get => _selectedAxis;
        set
        {
            if (SetProperty(ref _selectedAxis, value))
            {
                RaiseCommands();
            }
        }
    }

    public string SelectedSpeedName
    {
        get => _selectedSpeedName;
        set
        {
            if (SetProperty(ref _selectedSpeedName, value ?? ""))
            {
                ApplySelectedSpeed();
            }
        }
    }

    public string SpeedValueText
    {
        get => _speedValueText;
        set => SetProperty(ref _speedValueText, value ?? "");
    }

    public string RelativeDistanceText
    {
        get => _relativeDistanceText;
        set => SetProperty(ref _relativeDistanceText, value ?? "");
    }

    public string AbsolutePositionText
    {
        get => _absolutePositionText;
        set => SetProperty(ref _absolutePositionText, value ?? "");
    }

    public bool IsJogMode
    {
        get => _isJogMode;
        set
        {
            if (value && SetProperty(ref _isJogMode, true))
            {
                _isRelativeMode = false;
                _isAbsoluteMode = false;
                RaisePropertyChanged(nameof(IsRelativeMode));
                RaisePropertyChanged(nameof(IsAbsoluteMode));
                RaiseCommands();
            }
        }
    }

    public bool IsRelativeMode
    {
        get => _isRelativeMode;
        set
        {
            if (value && SetProperty(ref _isRelativeMode, true))
            {
                _isJogMode = false;
                _isAbsoluteMode = false;
                RaisePropertyChanged(nameof(IsJogMode));
                RaisePropertyChanged(nameof(IsAbsoluteMode));
                RaiseCommands();
            }
        }
    }

    public bool IsAbsoluteMode
    {
        get => _isAbsoluteMode;
        set
        {
            if (value && SetProperty(ref _isAbsoluteMode, true))
            {
                _isJogMode = false;
                _isRelativeMode = false;
                RaisePropertyChanged(nameof(IsJogMode));
                RaisePropertyChanged(nameof(IsRelativeMode));
                RaiseCommands();
            }
        }
    }

    public string GateMessage
    {
        get => _gateMessage;
        private set => SetProperty(ref _gateMessage, value);
    }

    public bool HasGateHint => !string.IsNullOrWhiteSpace(GateMessage);

    public bool SpeedLimited
    {
        get => _speedLimited;
        private set => SetProperty(ref _speedLimited, value);
    }

    public bool MotionAllowed
    {
        get => _motionAllowed;
        private set => SetProperty(ref _motionAllowed, value);
    }

    public bool OutputAllowed
    {
        get => _outputAllowed;
        private set => SetProperty(ref _outputAllowed, value);
    }

    public string ConnectionText
    {
        get => _connectionText;
        private set => SetProperty(ref _connectionText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool HasAxes => Axes.Count > 0;

    public bool HasCylinders => Cylinders.Count > 0;

    public bool HasInputs => Inputs.Count > 0;

    public bool HasOutputs => Outputs.Count > 0;

    public string? JoggingAxis => _joggingAxis;

    public Task StopActiveJogAsync() => StopJogIfNeededAsync();

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ThrowIfDisposed();
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        RebuildFromConfig();
        RefreshGate();
        RefreshConnectionText();
        StartPolling();
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
        StopPolling();
        _ = StopJogIfNeededAsync();
    }

    /// <summary>Resume 0.2s polling after the view reloads if the page is still active.</summary>
    public void OnViewLoaded()
    {
        if (_disposed || !IsActive)
        {
            return;
        }

        StartPolling();
    }

    /// <summary>Stop polling when the view leaves the visual tree, including window close.</summary>
    public void OnViewUnloaded()
    {
        if (_disposed)
        {
            return;
        }

        PausePolling();
        _ = StopJogIfNeededAsync();
    }

    public void RefreshLive()
    {
        if (_disposed)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _liveRefreshBusy, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _liveRefreshPending, 1);
            return;
        }

        Interlocked.Exchange(ref _liveRefreshPending, 0);
        RefreshCount++;
        RaisePropertyChanged(nameof(RefreshCount));
        RefreshConnectionText();
        var generation = Volatile.Read(ref _liveRefreshGeneration);
        _liveRefresh = RefreshLiveAsync(generation);
    }

    private async Task RefreshLiveAsync(int generation)
    {
        try
        {
            DebugLiveSnapshot snapshot;
            try
            {
                snapshot = await Task.Run(ReadLiveSnapshot).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            Dispatch(() => ApplyLiveSnapshot(generation, snapshot));
        }
        finally
        {
            Interlocked.Exchange(ref _liveRefreshBusy, 0);
            if (Interlocked.Exchange(ref _liveRefreshPending, 0) == 1 && IsPolling && !_disposed)
            {
                Dispatch(RefreshLive);
            }
        }
    }

    private DebugLiveSnapshot ReadLiveSnapshot()
    {
        DebugGate? gate = null;
        string? gateError = null;
        try
        {
            gate = _debug.GetGate();
        }
        catch (Exception ex)
        {
            gateError = ex.Message;
        }

        IReadOnlyList<AxisStatus> axes = [];
        IReadOnlyList<CylinderStatus> cylinders = [];
        IReadOnlyList<IoSample> inputs = [];
        IReadOnlyList<IoSample> outputs = [];
        if (_motion.IsConnected)
        {
            try
            {
                axes = _motion.ReadAxisStatuses();
            }
            catch (Exception)
            {
            }

            try
            {
                cylinders = _motion.ReadCylinderStatuses();
            }
            catch (Exception)
            {
            }

            try
            {
                inputs = _motion.ReadDigitalInputs();
            }
            catch (Exception)
            {
            }

            try
            {
                outputs = _motion.ReadDigitalOutputs();
            }
            catch (Exception)
            {
            }
        }

        return new DebugLiveSnapshot(gate, gateError, axes, cylinders, inputs, outputs);
    }

    private void ApplyLiveSnapshot(int generation, DebugLiveSnapshot snapshot)
    {
        if (_disposed || generation != Volatile.Read(ref _liveRefreshGeneration))
        {
            return;
        }

        ApplyGate(snapshot.Gate, snapshot.GateError);
        ApplyAxisStatuses(snapshot.Axes);
        ApplyCylinderStatuses(snapshot.Cylinders);
        ApplyIo(Inputs, snapshot.Inputs);
        ApplyIo(Outputs, snapshot.Outputs);
        RaiseCommands();
    }

    private readonly record struct DebugLiveSnapshot(
        DebugGate? Gate,
        string? GateError,
        IReadOnlyList<AxisStatus> Axes,
        IReadOnlyList<CylinderStatus> Cylinders,
        IReadOnlyList<IoSample> Inputs,
        IReadOnlyList<IoSample> Outputs);

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method (ARCH §1.2).</summary>
    public async Task StopAllAsync()
    {
        if (!EnsurePermission())
        {
            return;
        }

        try
        {
            // Cancel an in-flight jog before the stop returns, so a start that finishes later still sends its stop.
            if (_joggingAxis is not null || _jogStarting)
            {
                _joggingAxis = null;
                _jogToken++;
                RaisePropertyChanged(nameof(JoggingAxis));
            }

            var stopped = await _debug.StopAllMotorsAsync().ConfigureAwait(true);
            ReportResult(stopped, "已停止所有电机。", "停止所有电机失败。");
            RefreshAfterAction();
        }
        catch (Exception ex)
        {
            _dialogs.Inform("停止所有电机失败：" + ex.Message);
        }
    }

    public async Task ClearAllFaultsAsync()
    {
        if (!CanClearFaults())
        {
            InformIfBlocked(motion: true);
            return;
        }

        await RunBusyAsync(async () =>
        {
            var cleared = await _debug.ClearAllFaultsAsync().ConfigureAwait(true);
            ReportResult(cleared, "已清除所有轴故障。", "清除故障失败。");
        }).ConfigureAwait(true);
    }

    public async Task HomeAsync(DebugAxisRowViewModel? axis)
    {
        axis ??= SelectedAxis;
        if (axis is null)
        {
            _dialogs.Inform(SelectAxisMessage);
            return;
        }

        if (!CanAxisMotion(axis))
        {
            InformIfBlocked(motion: true);
            return;
        }

        await RunBusyAsync(async () =>
        {
            var homed = await _debug.HomeAsync(axis.Name).ConfigureAwait(true);
            ReportResult(homed, "轴 " + axis.Name + " 回零完成。", "回零失败。");
        }).ConfigureAwait(true);
    }

    public async Task SetZeroAsync(DebugAxisRowViewModel? axis)
    {
        axis ??= SelectedAxis;
        if (axis is null)
        {
            _dialogs.Inform(SelectAxisMessage);
            return;
        }

        if (!EnsurePermission())
        {
            return;
        }

        if (axis.HomeKind != AxisHomeKind.AbsoluteEncoder)
        {
            _dialogs.Inform(SetZeroNotAbsoluteMessage);
            return;
        }

        if (!CanAxisMotion(axis))
        {
            InformIfBlocked(motion: true);
            return;
        }

        if (!_dialogs.Confirm(SetZeroConfirmMessage(axis.Name)))
        {
            return;
        }

        var persist = _dialogs.Confirm(PersistAxisJsonConfirmMessage(axis.Name));
        await RunBusyAsync(async () =>
        {
            var zeroed = await _debug.SetZeroAsync(axis.Name, persist).ConfigureAwait(true);
            ReportResult(zeroed, "轴 " + axis.Name + " 已设零点。", "设零点失败。");
        }).ConfigureAwait(true);
    }

    public async Task ClearFaultAsync(DebugAxisRowViewModel? axis)
    {
        axis ??= SelectedAxis;
        if (axis is null)
        {
            _dialogs.Inform(SelectAxisMessage);
            return;
        }

        if (!CanAxisMotion(axis))
        {
            InformIfBlocked(motion: true);
            return;
        }

        await RunBusyAsync(async () =>
        {
            var cleared = await _debug.ClearFaultAsync(axis.Name).ConfigureAwait(true);
            ReportResult(cleared, "轴 " + axis.Name + " 故障已清除。", "清除故障失败。");
        }).ConfigureAwait(true);
    }

    public async Task EnableAsync(DebugAxisRowViewModel? axis)
    {
        axis ??= SelectedAxis;
        if (axis is null)
        {
            _dialogs.Inform(SelectAxisMessage);
            return;
        }

        if (!CanAxisMotion(axis))
        {
            InformIfBlocked(motion: true);
            return;
        }

        await RunBusyAsync(async () =>
        {
            var enabled = await _debug.EnableAsync(axis.Name).ConfigureAwait(true);
            ReportResult(enabled, "轴 " + axis.Name + " 已使能。", "使能失败。");
        }).ConfigureAwait(true);
    }

    public async Task FindTravelAsync(DebugAxisRowViewModel? axis)
    {
        axis ??= SelectedAxis;
        if (axis is null)
        {
            _dialogs.Inform(SelectAxisMessage);
            return;
        }

        if (!CanFindTravel(axis))
        {
            InformIfBlocked(motion: true);
            return;
        }

        await RunBusyAsync(async () =>
        {
            var found = await _debug.FindAxisTravelAsync(axis.Name).ConfigureAwait(true);
            if (!found.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(found.Message) ? "寻限位失败。" : found.Message);
                StatusText = found.Message;
                return;
            }

            var message = string.IsNullOrWhiteSpace(found.Message) ? "轴 " + axis.Name + " 寻限位完成。" : found.Message;
            StatusText = message;
            _toasts.Show(message, ToastKind.Success);
        }).ConfigureAwait(true);
    }

    public async Task JogPressAsync(DebugHandleButtonViewModel? button)
    {
        if (button is null || !IsJogMode)
        {
            return;
        }

        if (_joggingAxis is not null)
        {
            return;
        }

        if (!TryGetSpeed(out var speed))
        {
            _dialogs.Inform(InvalidSpeedMessage);
            return;
        }

        if (!EnsurePermission())
        {
            return;
        }

        if (!MotionAllowed)
        {
            InformIfBlocked(motion: true);
            return;
        }

        SelectAxisByName(button.AxisName);

        // Record the jog before the start command returns, so a release, unload, or stop during the await can cancel it.
        var axisName = button.AxisName;
        _joggingAxis = axisName;
        var token = ++_jogToken;
        RaisePropertyChanged(nameof(JoggingAxis));

        // Keep starts and their deferred stops in order. A new press waits until the previous start has finished,
        // including a stop owed because that press was released while its start was still in flight.
        var previous = _jogSequence;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _jogSequence = finished.Task;
        try
        {
            await previous.ConfigureAwait(true);

            if (!string.Equals(_joggingAxis, axisName, StringComparison.Ordinal) || _jogToken != token)
            {
                // Released or stopped before this start was issued.
                return;
            }

            _jogStarting = true;
            var started = false;
            try
            {
                var result = await _debug.JogStartAsync(axisName, button.Direction, speed).ConfigureAwait(true);
                started = result.Success;
                if (!started)
                {
                    _dialogs.Inform(string.IsNullOrWhiteSpace(result.Message) ? "点动失败。" : result.Message);
                    StatusText = result.Message;
                    RefreshGate();
                }
                else if (string.Equals(_joggingAxis, axisName, StringComparison.Ordinal) && _jogToken == token)
                {
                    StatusText = "点动 " + button.Label;
                }
            }
            catch (Exception ex)
            {
                _dialogs.Inform("点动失败：" + ex.Message);
            }
            finally
            {
                _jogStarting = false;
            }

            if (!started)
            {
                if (_jogToken == token)
                {
                    _joggingAxis = null;
                    RaisePropertyChanged(nameof(JoggingAxis));
                }

                return;
            }

            if (!string.Equals(_joggingAxis, axisName, StringComparison.Ordinal) || _jogToken != token)
            {
                // Released or stopped while the start command was still in flight. Stop now, after the start has reached the board.
                await StopAxisJogAsync(axisName).ConfigureAwait(true);
            }
        }
        finally
        {
            finished.TrySetResult();
        }
    }

    public async Task JogReleaseAsync(DebugHandleButtonViewModel? button)
    {
        var axisName = button?.AxisName ?? _joggingAxis;
        if (string.IsNullOrWhiteSpace(axisName) || _joggingAxis is null)
        {
            return;
        }

        if (!string.Equals(_joggingAxis, axisName, StringComparison.Ordinal))
        {
            return;
        }

        await StopJogIfNeededAsync().ConfigureAwait(true);
    }

    public async Task HandleMoveAsync(DebugHandleButtonViewModel? button)
    {
        if (button is null || IsJogMode)
        {
            return;
        }

        if (_issuingMove)
        {
            return;
        }

        if (!TryGetSpeed(out var speed))
        {
            _dialogs.Inform(InvalidSpeedMessage);
            return;
        }

        if (!EnsurePermission())
        {
            return;
        }

        if (!MotionAllowed)
        {
            InformIfBlocked(motion: true);
            return;
        }

        SelectAxisByName(button.AxisName);
        _issuingMove = true;
        RaiseCommands();
        try
        {
            if (IsRelativeMode)
            {
                await MoveRelativeAsync(button, speed).ConfigureAwait(true);
            }
            else if (IsAbsoluteMode)
            {
                await MoveAbsoluteAsync(button, speed).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            _dialogs.Inform("运动下发失败：" + ex.Message);
        }
        finally
        {
            _issuingMove = false;
            RaiseCommands();
            RefreshAfterAction();
        }
    }

    public async Task CylinderExtendAsync(DebugCylinderCardViewModel? cylinder)
    {
        await RunCylinderAsync(cylinder, "伸出", name => _debug.CylinderExtendAsync(name)).ConfigureAwait(true);
    }

    public async Task CylinderRetractAsync(DebugCylinderCardViewModel? cylinder)
    {
        await RunCylinderAsync(cylinder, "缩回", name => _debug.CylinderRetractAsync(name)).ConfigureAwait(true);
    }

    public async Task CylinderActAsync(DebugCylinderCardViewModel? cylinder)
    {
        await RunCylinderAsync(cylinder, "动作", name => _debug.CylinderActAsync(name)).ConfigureAwait(true);
    }

    public async Task ToggleOutputAsync(DebugIoRowViewModel? output)
    {
        if (output is null || !output.IsOutput)
        {
            return;
        }

        if (!CanToggleOutput(output))
        {
            InformIfBlocked(motion: false);
            return;
        }

        var next = !output.IsOn;
        await RunBusyAsync(async () =>
        {
            var written = await _debug.WriteOutputAsync(output.Name, next).ConfigureAwait(true);
            ReportResult(written, "输出 " + output.Name + (next ? " 已打开。" : " 已关闭。"), "写输出失败。");
        }).ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _liveRefreshGeneration);
        StopPolling();
        _refreshTimer.Tick -= _refreshTickHandler;
        _motion.ConnectionStateChanged -= _connectionChangedHandler;
        _auth.CurrentChanged -= _authChangedHandler;
        _ = StopJogIfNeededAsync();
    }

    private void ExecuteStopAll() => _ = StopAllAsync();

    private void ExecuteClearAllFaults() => _ = ClearAllFaultsAsync();

    private void ExecuteRefresh()
    {
        if (!EnsurePermission())
        {
            return;
        }

        RefreshLive();
    }

    private void ExecuteHome(DebugAxisRowViewModel axis) => _ = HomeAsync(axis);

    private void ExecuteSetZero(DebugAxisRowViewModel axis) => _ = SetZeroAsync(axis);

    private void ExecuteClearFault(DebugAxisRowViewModel axis) => _ = ClearFaultAsync(axis);

    private void ExecuteEnable(DebugAxisRowViewModel axis) => _ = EnableAsync(axis);

    private void ExecuteFindTravel(DebugAxisRowViewModel axis) => _ = FindTravelAsync(axis);

    private void ExecuteHandleMove(DebugHandleButtonViewModel button) => _ = HandleMoveAsync(button);

    private void ExecuteCylinderExtend(DebugCylinderCardViewModel cylinder) => _ = CylinderExtendAsync(cylinder);

    private void ExecuteCylinderRetract(DebugCylinderCardViewModel cylinder) => _ = CylinderRetractAsync(cylinder);

    private void ExecuteCylinderAct(DebugCylinderCardViewModel cylinder) => _ = CylinderActAsync(cylinder);

    private void ExecuteToggleOutput(DebugIoRowViewModel output) => _ = ToggleOutputAsync(output);

    private bool CanStop() => !_disposed && HasManualDebugPermission;

    private bool CanRefresh() => !_disposed && HasManualDebugPermission;

    private bool CanClearFaults() => CanOperate && !_busy && MotionAllowed;

    private bool CanAxisMotion(DebugAxisRowViewModel? axis) =>
        axis is not null && CanOperate && !_busy && MotionAllowed;

    private bool CanSetZero(DebugAxisRowViewModel? axis) =>
        CanAxisMotion(axis) && axis!.HomeKind == AxisHomeKind.AbsoluteEncoder;

    private bool CanFindTravel(DebugAxisRowViewModel? axis) => CanAxisMotion(axis);

    private bool CanHandleMove(DebugHandleButtonViewModel? button) =>
        button is not null && CanOperate && !_busy && !_issuingMove && MotionAllowed && !IsJogMode;

    private bool CanCylinder(DebugCylinderCardViewModel? cylinder) =>
        cylinder is not null && CanOperate && !_busy && OutputAllowed;

    private bool CanToggleOutput(DebugIoRowViewModel? output) =>
        output is { IsOutput: true } && CanOperate && !_busy && OutputAllowed;

    private async Task MoveRelativeAsync(DebugHandleButtonViewModel button, double speed)
    {
        if (!TryParseFinite(RelativeDistanceText, out var magnitude) || magnitude == 0)
        {
            _dialogs.Inform(InvalidDistanceMessage);
            return;
        }

        var distance = button.Direction == JogDirection.Positive ? Math.Abs(magnitude) : -Math.Abs(magnitude);
        var current = _motion.GetAxisStatus(button.AxisName)?.CommandPosition ?? 0;
        if (!ConfirmSoftTravel(button.AxisName, current + distance))
        {
            return;
        }

        var moved = await _debug.MoveRelativeAsync(button.AxisName, distance, speed).ConfigureAwait(true);
        ReportResult(moved, "已下发相对运动。", "相对运动失败。");
    }

    private async Task MoveAbsoluteAsync(DebugHandleButtonViewModel button, double speed)
    {
        if (!TryParseFinite(AbsolutePositionText, out var position))
        {
            _dialogs.Inform(InvalidPositionMessage);
            return;
        }

        if (!ConfirmSoftTravel(button.AxisName, position))
        {
            return;
        }

        var moved = await _debug.MoveAbsoluteAsync(button.AxisName, position, speed).ConfigureAwait(true);
        ReportResult(moved, "已下发绝对运动。", "绝对运动失败。");
    }

    private bool ConfirmSoftTravel(string axisName, double target)
    {
        var check = _debug.CheckSoftTravel(axisName, target);
        if (check is SoftTravelCheck.Inside or SoftTravelCheck.NotRecorded)
        {
            return true;
        }

        if (check == SoftTravelCheck.Unreadable)
        {
            _dialogs.Inform(SoftTravelUnreadableMessage);
            StatusText = SoftTravelUnreadableMessage;
            return false;
        }

        if (!_dialogs.Confirm(SoftTravelConfirmMessage(axisName, target)))
        {
            StatusText = "已取消越界运动。";
            return false;
        }

        return true;
    }

    private async Task RunCylinderAsync(
        DebugCylinderCardViewModel? cylinder,
        string action,
        Func<string, Task<OperationResult>> run)
    {
        if (cylinder is null)
        {
            return;
        }

        if (!CanCylinder(cylinder))
        {
            InformIfBlocked(motion: false);
            return;
        }

        await RunBusyAsync(async () =>
        {
            var result = await run(cylinder.Name).ConfigureAwait(true);
            ReportResult(result, "气缸 " + cylinder.Name + " " + action + "完成。", "气缸" + action + "失败。");
        }).ConfigureAwait(true);
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        _busy = true;
        RaiseCommands();
        try
        {
            await action().ConfigureAwait(true);
            RefreshAfterAction();
        }
        catch (Exception ex)
        {
            _dialogs.Inform("操作失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
            RaiseCommands();
        }
    }

    private async Task StopJogIfNeededAsync()
    {
        var axisName = _joggingAxis;
        if (string.IsNullOrWhiteSpace(axisName))
        {
            return;
        }

        _joggingAxis = null;
        _jogToken++;
        RaisePropertyChanged(nameof(JoggingAxis));
        if (_jogStarting)
        {
            // Start is still in flight. JogPressAsync sends the stop after the start returns.
            return;
        }

        await StopAxisJogAsync(axisName).ConfigureAwait(true);
    }

    private async Task StopAxisJogAsync(string axisName)
    {
        try
        {
            var stopped = await _debug.JogStopAsync(axisName).ConfigureAwait(true);
            if (!stopped.Success)
            {
                _dialogs.Inform(string.IsNullOrWhiteSpace(stopped.Message) ? "点动停止失败。" : stopped.Message);
            }
        }
        catch (Exception ex)
        {
            _dialogs.Inform("点动停止失败：" + ex.Message);
        }
    }

    private void RebuildFromConfig()
    {
        AxisGroups.Clear();
        SpeedNames.Clear();
        if (_motion.IsConnected)
        {
            foreach (var group in _motion.Config.AxisGroups)
            {
                if (!string.IsNullOrWhiteSpace(group.Name))
                {
                    AxisGroups.Add(group.Name);
                }
            }

            foreach (var speed in _motion.Config.Speeds)
            {
                if (!string.IsNullOrWhiteSpace(speed.Name))
                {
                    SpeedNames.Add(speed.Name);
                }
            }
        }

        if (AxisGroups.Count > 0 && !AxisGroups.Contains(SelectedGroupName))
        {
            _selectedGroupName = AxisGroups[0];
            RaisePropertyChanged(nameof(SelectedGroupName));
        }
        else if (AxisGroups.Count == 0)
        {
            _selectedGroupName = "";
            RaisePropertyChanged(nameof(SelectedGroupName));
        }

        if (SpeedNames.Count > 0 && !SpeedNames.Contains(SelectedSpeedName))
        {
            _selectedSpeedName = SpeedNames[0];
            RaisePropertyChanged(nameof(SelectedSpeedName));
            ApplySelectedSpeed();
        }

        RebuildAxesAndHandle();
        RebuildCylindersAndIo();
    }

    private void RebuildAxesAndHandle()
    {
        var names = VisibleAxisNames();
        var remaining = Axes.ToDictionary(row => row.Name, StringComparer.Ordinal);
        var rebuilt = new List<DebugAxisRowViewModel>();
        foreach (var name in names)
        {
            if (!remaining.Remove(name, out var row))
            {
                row = new DebugAxisRowViewModel(name, HomeKindOf(name));
            }
            else
            {
                row.ApplyHomeKind(HomeKindOf(name));
            }

            rebuilt.Add(row);
        }

        Axes.Clear();
        foreach (var row in rebuilt)
        {
            Axes.Add(row);
        }

        if (SelectedAxis is null || Axes.All(row => !string.Equals(row.Name, SelectedAxis.Name, StringComparison.Ordinal)))
        {
            SelectedAxis = Axes.FirstOrDefault();
        }
        else
        {
            SelectedAxis = Axes.First(row => string.Equals(row.Name, SelectedAxis.Name, StringComparison.Ordinal));
        }

        HandleButtons.Clear();
        foreach (var name in names)
        {
            HandleButtons.Add(new DebugHandleButtonViewModel(name, JogDirection.Negative, name + "−"));
            HandleButtons.Add(new DebugHandleButtonViewModel(name, JogDirection.Positive, name + "+"));
        }

        RaisePropertyChanged(nameof(HasAxes));
    }

    private void RebuildCylindersAndIo()
    {
        Cylinders.Clear();
        Inputs.Clear();
        Outputs.Clear();
        if (!_motion.IsConnected)
        {
            RaiseIoFlags();
            return;
        }

        foreach (var cylinder in _motion.Config.Cylinders)
        {
            Cylinders.Add(new DebugCylinderCardViewModel(cylinder.Name));
        }

        foreach (var input in _motion.Config.DigitalInputs)
        {
            Inputs.Add(new DebugIoRowViewModel(input.Name, input.Channel, isOutput: false));
        }

        foreach (var output in _motion.Config.DigitalOutputs)
        {
            Outputs.Add(new DebugIoRowViewModel(output.Name, output.Channel, isOutput: true));
        }

        RaiseIoFlags();
    }

    private IReadOnlyList<string> VisibleAxisNames()
    {
        if (!_motion.IsConnected)
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(SelectedGroupName))
        {
            var group = _motion.Config.AxisGroups.FirstOrDefault(item =>
                string.Equals(item.Name, SelectedGroupName, StringComparison.Ordinal));
            if (group is not null)
            {
                return group.Axes.Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
            }
        }

        return _motion.Config.Axes.Select(axis => axis.Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToArray();
    }

    private AxisHomeKind HomeKindOf(string axisName)
    {
        var axis = _motion.Config.Axes.FirstOrDefault(item =>
            string.Equals(item.Name, axisName, StringComparison.Ordinal));
        return axis?.HomeKind ?? AxisHomeKind.Pulse;
    }

    private void ApplyAxisStatuses(IReadOnlyList<AxisStatus> statuses)
    {
        var byName = statuses.ToDictionary(status => status.Name, StringComparer.Ordinal);
        foreach (var row in Axes)
        {
            if (byName.TryGetValue(row.Name, out var status))
            {
                row.Apply(status);
            }
        }
    }

    private void ApplyCylinderStatuses(IReadOnlyList<CylinderStatus> statuses)
    {
        var byName = statuses.ToDictionary(status => status.Name, StringComparer.Ordinal);
        foreach (var card in Cylinders)
        {
            if (byName.TryGetValue(card.Name, out var status))
            {
                card.Apply(status);
            }
        }
    }

    private static void ApplyIo(ObservableCollection<DebugIoRowViewModel> rows, IReadOnlyList<IoSample> samples)
    {
        var byName = samples.ToDictionary(sample => sample.Name, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (byName.TryGetValue(row.Name, out var sample))
            {
                row.Apply(sample);
            }
        }
    }

    private void RefreshGate()
    {
        DebugGate gate;
        try
        {
            gate = _debug.GetGate();
        }
        catch (Exception ex)
        {
            ApplyGate(null, ex.Message);
            return;
        }

        ApplyGate(gate, null);
    }

    private void ApplyGate(DebugGate? gate, string? error)
    {
        if (gate is null)
        {
            MotionAllowed = false;
            OutputAllowed = false;
            SpeedLimited = false;
            GateMessage = "读取互锁状态失败：" + (error ?? "");
            RaisePropertyChanged(nameof(HasGateHint));
            RaisePropertyChanged(nameof(CanOperate));
            return;
        }

        MotionAllowed = gate.MotionAllowed;
        OutputAllowed = gate.OutputAllowed;
        SpeedLimited = gate.SpeedLimited;
        if (!HasManualDebugPermission)
        {
            GateMessage = OperatorDeniedMessage;
        }
        else
        {
            GateMessage = gate.Message ?? "";
        }

        RaisePropertyChanged(nameof(HasGateHint));
        RaisePropertyChanged(nameof(CanOperate));
        RaisePropertyChanged(nameof(HasManualDebugPermission));
    }

    private void RefreshConnectionText()
    {
        ConnectionText = _motion.ConnectionState switch
        {
            MotionConnectionState.Connected => "已连接",
            MotionConnectionState.Connecting => "连接中",
            MotionConnectionState.Resetting => "复位中",
            MotionConnectionState.Failed => "连接失败",
            _ => "未连接",
        };
    }

    private void ApplySelectedSpeed()
    {
        if (!_motion.IsConnected || string.IsNullOrWhiteSpace(SelectedSpeedName))
        {
            return;
        }

        var profile = _motion.Config.Speeds.FirstOrDefault(speed =>
            string.Equals(speed.Name, SelectedSpeedName, StringComparison.Ordinal));
        if (profile is not null && profile.MoveVel > 0)
        {
            SpeedValueText = profile.MoveVel.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    private void OnConnectionChanged()
    {
        RebuildFromConfig();
        RefreshGate();
        RefreshConnectionText();
        if (IsPolling)
        {
            RefreshLive();
        }

        RaiseCommands();
    }

    private void OnAuthChanged()
    {
        RefreshGate();
        RaiseCommands();
    }

    private void StartPolling()
    {
        IsPolling = true;
        RaisePropertyChanged(nameof(IsPolling));
        RefreshLive();
        _refreshTimer.Start();
    }

    private void PausePolling()
    {
        _refreshTimer.Stop();
        Interlocked.Increment(ref _liveRefreshGeneration);
        IsPolling = false;
        RaisePropertyChanged(nameof(IsPolling));
    }

    private void StopPolling()
    {
        PausePolling();
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
    }

    private void RefreshAfterAction()
    {
        RefreshGate();
        if (IsPolling)
        {
            RefreshLive();
        }

        RaiseCommands();
    }

    private void ReportResult(OperationResult result, string successFallback, string failFallback)
    {
        if (result.Success)
        {
            var message = string.IsNullOrWhiteSpace(result.Message) ? successFallback : result.Message;
            StatusText = message;
            _toasts.Show(message, ToastKind.Success);
            return;
        }

        var fail = string.IsNullOrWhiteSpace(result.Message) ? failFallback : result.Message;
        StatusText = fail;
        _dialogs.Inform(fail);
        RefreshGate();
    }

    private bool EnsurePermission()
    {
        if (HasManualDebugPermission)
        {
            return true;
        }

        _dialogs.Inform(OperatorDeniedMessage);
        StatusText = OperatorDeniedMessage;
        return false;
    }

    private void InformIfBlocked(bool motion)
    {
        if (!EnsurePermission())
        {
            return;
        }

        RefreshGate();
        if (motion && MotionAllowed)
        {
            return;
        }

        if (!motion && OutputAllowed)
        {
            return;
        }

        var message = string.IsNullOrWhiteSpace(GateMessage) ? "当前禁止手动操作。" : GateMessage;
        _dialogs.Inform(message);
        StatusText = message;
    }

    private bool TryGetSpeed(out double speed)
    {
        speed = 0;
        return TryParseFinite(SpeedValueText, out speed) && speed > 0;
    }

    private static bool TryParseFinite(string text, out double value)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
        {
            return double.IsFinite(value);
        }

        value = 0;
        return false;
    }

    private void SelectAxisByName(string axisName)
    {
        var row = Axes.FirstOrDefault(item => string.Equals(item.Name, axisName, StringComparison.Ordinal));
        if (row is not null)
        {
            SelectedAxis = row;
        }
    }

    private void RaiseCommands()
    {
        StopAllCommand.RaiseCanExecuteChanged();
        ClearAllFaultsCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        HomeCommand.RaiseCanExecuteChanged();
        SetZeroCommand.RaiseCanExecuteChanged();
        ClearFaultCommand.RaiseCanExecuteChanged();
        EnableCommand.RaiseCanExecuteChanged();
        FindTravelCommand.RaiseCanExecuteChanged();
        HandleMoveCommand.RaiseCanExecuteChanged();
        CylinderExtendCommand.RaiseCanExecuteChanged();
        CylinderRetractCommand.RaiseCanExecuteChanged();
        CylinderActCommand.RaiseCanExecuteChanged();
        ToggleOutputCommand.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(CanOperate));
        RaisePropertyChanged(nameof(HasManualDebugPermission));
    }

    private void RaiseIoFlags()
    {
        RaisePropertyChanged(nameof(HasCylinders));
        RaisePropertyChanged(nameof(HasInputs));
        RaisePropertyChanged(nameof(HasOutputs));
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

}
