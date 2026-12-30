using System.IO;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.App.Services;

/// <summary>
/// 板卡连接管理：启动时按 AutoOpen 后台打开板卡，提供重连与复位，
/// 并与启动老化、回零、寻限位互斥（SPEC FR-27、原 HardwareConnectionService）。
/// </summary>
public sealed class HardwareConnectionService
{
    public static readonly TimeSpan ConnectWait = TimeSpan.FromSeconds(15);

    public static readonly TimeSpan ResetWait = TimeSpan.FromSeconds(50);

    public static readonly TimeSpan MotionJobWait = TimeSpan.FromSeconds(AgingLimits.HomeTimeoutSeconds);

    private readonly IMotionAdapter _motion;
    private readonly IAgingEngine _aging;
    private readonly IDebugService _debug;
    private readonly IBoardOperationGate _board;
    private readonly IOperationLog? _log;
    private readonly object _opLock = new();
    private readonly string _programDirectory;
    private bool _exiting;
    private CancellationTokenSource? _resetCts;
    private Task? _activeResetTask;
    private CancellationTokenSource? _connectCts;
    private Task? _activeConnectTask;

    public HardwareConnectionService(
        IMotionAdapter motion,
        IAgingEngine aging,
        IDebugService debug,
        IBoardOperationGate board,
        IOperationLog? log = null,
        string? programDirectory = null)
    {
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _aging = aging ?? throw new ArgumentNullException(nameof(aging));
        _debug = debug ?? throw new ArgumentNullException(nameof(debug));
        _board = board ?? throw new ArgumentNullException(nameof(board));
        _log = log;
        _programDirectory = string.IsNullOrWhiteSpace(programDirectory)
            ? AppContext.BaseDirectory
            : programDirectory;
        _motion.ConnectionStateChanged += OnMotionStateChanged;
        _aging.StateChanged += OnAgingStateChanged;
    }

    private void OnMotionStateChanged(MotionConnectionState _) => RaiseStateChanged();

    private void OnAgingStateChanged(AgingEngineState _) => RaiseStateChanged();

    /// <summary>状态变化，可能在后台线程触发。</summary>
    public event EventHandler? StateChanged;

    public bool IsBusy =>
        _board.IsBusy
        || _aging.IsHoming
        || _debug.IsHoming
        || _debug.IsFindingTravel
        || IsAgingActive(_aging.State);

    public MotionConnectionState State
    {
        get
        {
            // Reset reconnects internally (Disconnect / Connect). Keep Resetting for the
            // whole gate occupancy so the UI and T28 do not flash 连接中.
            if (_board.Current == BoardOperation.Resetting
                || _motion.ConnectionState == MotionConnectionState.Resetting)
            {
                return MotionConnectionState.Resetting;
            }

            if (_board.Current == BoardOperation.Connecting
                || _motion.ConnectionState == MotionConnectionState.Connecting)
            {
                return MotionConnectionState.Connecting;
            }

            return _motion.IsConnected
                ? MotionConnectionState.Connected
                : _motion.ConnectionState == MotionConnectionState.Failed
                    ? MotionConnectionState.Failed
                    : MotionConnectionState.Disconnected;
        }
    }

    public string ConfigDirectory
    {
        get
        {
            var location = HardwareConfigLocation.Resolve(_programDirectory);
            if (!location.IsValid)
            {
                return "未确定（Data\\hardware.json 无效）";
            }

            var hardwarePath = AppPaths.Combine(_programDirectory, AppPaths.HardwareFile);
            return File.Exists(hardwarePath)
                ? location.Directory + "（由 Data\\hardware.json 指定）"
                : location.Directory;
        }
    }

    public string MachineDisplay
    {
        get
        {
            var machine = _motion.LoadedConfig.Machine;
            if (!string.IsNullOrWhiteSpace(machine.Name) && !string.IsNullOrWhiteSpace(machine.MachineId))
            {
                return machine.Name + "（" + machine.MachineId + "）";
            }

            if (!string.IsNullOrWhiteSpace(machine.Name))
            {
                return machine.Name;
            }

            return string.IsNullOrWhiteSpace(machine.MachineId) ? "未配置" : machine.MachineId;
        }
    }

    public string AdapterName
    {
        get
        {
            var type = _motion.LoadedConfig.Machine.ControllerType;
            return string.IsNullOrWhiteSpace(type) ? "未配置" : type;
        }
    }

    public int AxisCount => _motion.LoadedConfig.Axes.Count;

    public string SafetyOptions =>
        "安全门检测：" + (_motion.LoadedConfig.IsDoorEnable ? "启用" : "未启用")
        + "，光栅检测：" + (_motion.LoadedConfig.IsGratingEnable ? "启用" : "未启用");

    public string? SafetyConfigWarning =>
        BoardConnectionStatus.IsMissingSafetyInput(_motion.SafetyConfigWarning)
            ? _motion.SafetyConfigWarning
            : null;

    public string? LastError =>
        _motion.LastError
        ?? (_motion.AutoOpen || _motion.IsConnected
            ? null
            : "MC.json 设置为不自动打开板卡（AutoOpen=false），请点击“重新连接”");

    public string StatusText => BoardConnectionStatus.Format(State, SafetyConfigWarning);

    public string DetailText
    {
        get
        {
            var connectionError = State is MotionConnectionState.Disconnected or MotionConnectionState.Failed
                ? LastError ?? "未连接"
                : null;
            var safety = SafetyConfigWarning is { } warning
                ? "安全输入配置不完整，不能开始老化：" + warning
                : null;
            return string.Join("\n", new[] { connectionError, safety }.Where(text => text is not null));
        }
    }

    public bool CanReconnect =>
        !_exiting
        && State is MotionConnectionState.Disconnected or MotionConnectionState.Failed
        && !IsBusy;

    public bool CanReset =>
        !_exiting
        && State == MotionConnectionState.Connected
        && !IsBusy;

    public void PreventNewOperationsOnExit()
    {
        lock (_opLock)
        {
            _exiting = true;
        }
    }

    /// <summary>退出时禁止再开始老化、回零、寻限位和板卡连接/复位。</summary>
    public void PreventAgingStartOnExit()
    {
        PreventNewOperationsOnExit();
        _aging.PreventStartOnExit();
        _debug.PreventOperationsOnExit();
    }

    public Task ConnectOnStartupAsync()
    {
        if (!_motion.AutoOpen)
        {
            RaiseStateChanged();
            return Task.CompletedTask;
        }

        return ConnectAsync();
    }

    public Task ConnectAsync() => RunConnectAsync();

    public async Task<(bool Ok, string Message)> ResetBoardAsync()
    {
        if (RejectReason() is { } blocked)
        {
            Record("复位板卡", blocked, success: false);
            return (false, blocked);
        }

        if (_motion.ConnectionState != MotionConnectionState.Connected)
        {
            const string reason = "未连接，不能复位。";
            Record("复位板卡", reason, success: false);
            return (false, reason);
        }

        if (!_board.TryEnter(BoardOperation.Resetting))
        {
            Record("复位板卡", BoardOperationGate.BusyMessage, success: false);
            return (false, BoardOperationGate.BusyMessage);
        }

        var cts = new CancellationTokenSource();
        // Cold task: register CTS and the unwrapped task under the lock before any work starts,
        // so exit cannot miss an in-flight reset.
        var cold = new Task<Task<(bool Ok, string Message)>>(() => RunResetBoardAsync(cts.Token));
        var run = cold.Unwrap();
        lock (_opLock)
        {
            if (_exiting)
            {
                _board.Exit(BoardOperation.Resetting);
                cts.Dispose();
                return (false, "程序正在退出，取消复位");
            }

            _resetCts = cts;
            _activeResetTask = run;
        }

        RaiseStateChanged();
        cold.Start(TaskScheduler.Default);
        try
        {
            return await run.ConfigureAwait(false);
        }
        finally
        {
            lock (_opLock)
            {
                if (ReferenceEquals(_activeResetTask, run))
                {
                    _activeResetTask = null;
                }

                if (ReferenceEquals(_resetCts, cts))
                {
                    _resetCts = null;
                }
            }

            cts.Dispose();
        }
    }

    public Task CancelAndWaitResetAsync() => CancelAndWaitAsync(reset: true, ResetWait);

    public Task CancelAndWaitConnectAsync() => CancelAndWaitAsync(reset: false, ConnectWait);

    /// <summary>取消回零和寻限位，并在时限内等待它们结束。</summary>
    public async Task CancelAndWaitMotionJobAsync()
    {
        try
        {
            await _debug.StopAllMotorsAsync().WaitAsync(MotionJobWait).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 退出清理不向上抛出。
        }

        try
        {
            if (_aging.IsHoming)
            {
                await _aging.StopAsync().WaitAsync(MotionJobWait).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // 退出清理不向上抛出。
        }

        var started = DateTime.UtcNow;
        while (_debug.IsHoming || _debug.IsFindingTravel || _aging.IsHoming)
        {
            if (DateTime.UtcNow - started >= MotionJobWait)
            {
                return;
            }

            await Task.Delay(AgingLimits.HomePollInterval).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Cancels the service reset token and the adapter reset. Safe before the adapter CTS exists.
    /// </summary>
    public void RequestCancelReset()
    {
        CancellationTokenSource? cts;
        lock (_opLock)
        {
            cts = _resetCts;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _motion.CancelReset();
    }

    private async Task RunConnectAsync()
    {
        if (_exiting)
        {
            return;
        }

        if (RejectReason() is { } blocked)
        {
            Record("连接板卡", blocked, success: false);
            return;
        }

        if (!_board.TryEnter(BoardOperation.Connecting))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        var cold = new Task<Task>(() => RunConnectCoreAsync(cts.Token));
        var run = cold.Unwrap();
        lock (_opLock)
        {
            if (_exiting)
            {
                _board.Exit(BoardOperation.Connecting);
                cts.Dispose();
                return;
            }

            _connectCts = cts;
            _activeConnectTask = run;
        }

        RaiseStateChanged();
        cold.Start(TaskScheduler.Default);
        try
        {
            await run.ConfigureAwait(false);
        }
        finally
        {
            lock (_opLock)
            {
                if (ReferenceEquals(_activeConnectTask, run))
                {
                    _activeConnectTask = null;
                }

                if (ReferenceEquals(_connectCts, cts))
                {
                    _connectCts = null;
                }
            }

            cts.Dispose();
        }
    }

    private async Task RunConnectCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _motion.ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                Record("连接板卡", "失败：" + (result.Message ?? _motion.LastError ?? "未知原因"), success: false);
            }
            else
            {
                Record("连接板卡", AdapterName, success: true);
            }
        }
        catch (OperationCanceledException)
        {
            Record("连接板卡", "已取消", success: false);
        }
        catch (Exception ex)
        {
            Record("连接板卡", "异常：" + ex.Message, success: false);
        }
        finally
        {
            _board.Exit(BoardOperation.Connecting);
            RaiseStateChanged();
        }
    }

    private async Task<(bool Ok, string Message)> RunResetBoardAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (IsAgingActive(_aging.State))
            {
                Record("复位板卡", "老化进行中，拒绝复位", success: false);
                return (false, "老化进行中，不能复位板卡");
            }

            RaiseStateChanged();
            var result = await _motion.ResetAsync(cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                Record("复位板卡", AdapterName, success: true);
                return (true, "板卡复位完成，请重新回零");
            }

            var message = "板卡复位失败：" + (result.Message ?? _motion.LastError ?? "未知原因");
            Record("复位板卡", message, success: false);
            return (false, message);
        }
        catch (OperationCanceledException)
        {
            Record("复位板卡", "已取消", success: false);
            return (false, "板卡复位已取消");
        }
        catch (Exception ex)
        {
            Record("复位板卡", "异常：" + ex.Message, success: false);
            return (false, "板卡复位异常：" + ex.Message);
        }
        finally
        {
            _board.Exit(BoardOperation.Resetting);
            RaiseStateChanged();
        }
    }

    private async Task CancelAndWaitAsync(bool reset, TimeSpan timeout)
    {
        CancellationTokenSource? cts;
        Task? active;
        lock (_opLock)
        {
            cts = reset ? _resetCts : _connectCts;
            active = reset ? _activeResetTask : _activeConnectTask;
        }

        try
        {
            if (reset)
            {
                _motion.CancelReset();
            }
            else
            {
                _motion.CancelConnect();
            }

            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (active is null)
        {
            return;
        }

        try
        {
            await active.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 退出清理不向上抛出，超时后仍继续退出。
        }
    }

    private string? RejectReason()
    {
        if (_exiting)
        {
            return "程序正在退出，取消板卡操作";
        }

        if (IsAgingActive(_aging.State))
        {
            return "老化进行中，不能连接或复位板卡";
        }

        if (_aging.IsHoming || _debug.IsHoming)
        {
            return "回零进行中，不能连接或复位板卡";
        }

        if (_debug.IsFindingTravel)
        {
            return "寻限位进行中，不能连接或复位板卡";
        }

        if (_board.IsBusy)
        {
            return BoardOperationGate.BusyMessage;
        }

        return null;
    }

    private void Record(string action, string detail, bool success)
    {
        _log?.Record(new OperationLogWrite
        {
            Category = "板卡",
            Action = action,
            Detail = detail,
            Success = success,
        });
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    internal static bool IsAgingActive(AgingEngineState state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;
}
