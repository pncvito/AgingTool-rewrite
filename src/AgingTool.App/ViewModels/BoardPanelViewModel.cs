using System.Windows;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Motion;
using Prism.Commands;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 板卡连接侧栏。显示配置与连接状态，提供重新连接和复位板卡（SPEC FR-27、§5.2）。
/// 老化、回零、寻限位进行中禁止复位。界面没有软件急停按钮，也没有暂停按钮。
/// </summary>
public sealed class BoardPanelViewModel : BindableBase, IDisposable
{
    private readonly HardwareConnectionService _hardware;
    private readonly IAgingEngine _engine;
    private readonly IMotionAdapter _motion;
    private readonly IToastService _toasts;
    private readonly Action<Action> _dispatch;
    private readonly EventHandler _hardwareChangedHandler;
    private readonly Action<AgingEngineState> _engineChangedHandler;
    private readonly Action<MotionConnectionState> _connectionChangedHandler;

    private bool _listening;
    private bool _disposed;
    private bool _busy;
    private string _configDirectory = "—";
    private string _machine = "未配置";
    private string _board = "未配置";
    private string _axisCount = "0";
    private string _safetyOptions = "";
    private string _connectionStatus = BoardConnectionStatus.Disconnected;
    private string _statusDetail = "";

    public BoardPanelViewModel(
        HardwareConnectionService hardware,
        IAgingEngine engine,
        IMotionAdapter motion,
        IToastService toasts)
        : this(hardware, engine, motion, toasts, DispatchToUi)
    {
    }

    internal BoardPanelViewModel(
        HardwareConnectionService hardware,
        IAgingEngine engine,
        IMotionAdapter motion,
        IToastService toasts,
        Action<Action> dispatch)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        ReconnectCommand = new DelegateCommand(ExecuteReconnect, CanReconnect);
        ResetCommand = new DelegateCommand(ExecuteReset, CanReset);

        _hardwareChangedHandler = (_, _) => Dispatch(RefreshFromBackend);
        _engineChangedHandler = _ => Dispatch(RefreshFromBackend);
        _connectionChangedHandler = _ => Dispatch(RefreshFromBackend);

        Attach();
        RefreshFromBackend();
    }

    public string Title { get; } = "板卡连接";

    public DelegateCommand ReconnectCommand { get; }

    public DelegateCommand ResetCommand { get; }

    public string ConfigDirectory
    {
        get => _configDirectory;
        private set => SetProperty(ref _configDirectory, value);
    }

    public string Machine
    {
        get => _machine;
        private set => SetProperty(ref _machine, value);
    }

    public string Board
    {
        get => _board;
        private set => SetProperty(ref _board, value);
    }

    public string AxisCount
    {
        get => _axisCount;
        private set => SetProperty(ref _axisCount, value);
    }

    public string SafetyOptions
    {
        get => _safetyOptions;
        private set => SetProperty(ref _safetyOptions, value);
    }

    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set => SetProperty(ref _connectionStatus, value);
    }

    public string StatusDetail
    {
        get => _statusDetail;
        private set => SetProperty(ref _statusDetail, value);
    }

    public bool HasStatusDetail => !string.IsNullOrWhiteSpace(StatusDetail);

    public void OnViewLoaded()
    {
        if (_disposed)
        {
            return;
        }

        Attach();
        RefreshFromBackend();
    }

    public void OnViewUnloaded()
    {
        if (_disposed)
        {
            return;
        }

        Detach();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method.</summary>
    public async Task ReconnectAsync()
    {
        if (!CanReconnect())
        {
            return;
        }

        _busy = true;
        RefreshCommands();
        try
        {
            await _hardware.ConnectAsync().ConfigureAwait(true);
            RefreshFromBackend();
            if (_hardware.State == MotionConnectionState.Connected)
            {
                _toasts.Show("板卡已重新连接。", ToastKind.Success);
            }
            else if (!string.IsNullOrWhiteSpace(_hardware.LastError))
            {
                _toasts.Show(_hardware.LastError, ToastKind.Error);
            }
        }
        catch (Exception ex)
        {
            _toasts.Show("重新连接失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            _busy = false;
            RefreshFromBackend();
        }
    }

    /// <summary>Prism 8 has no AsyncDelegateCommand. Exceptions stay inside this method.</summary>
    public async Task ResetAsync()
    {
        if (!CanReset())
        {
            _toasts.Show(
                HardwareConnectionService.IsAgingActive(_engine.State)
                    ? "老化进行中，不能复位板卡"
                    : "当前状态不允许复位板卡",
                ToastKind.Warning);
            return;
        }

        _busy = true;
        RefreshCommands();
        try
        {
            _toasts.Show("板卡复位中（最长约 1 分钟）...", ToastKind.Info);
            var (ok, message) = await _hardware.ResetBoardAsync().ConfigureAwait(true);
            _toasts.Show(message, ok ? ToastKind.Success : ToastKind.Error);
        }
        catch (Exception ex)
        {
            _toasts.Show("复位板卡失败：" + ex.Message, ToastKind.Error);
        }
        finally
        {
            _busy = false;
            RefreshFromBackend();
        }
    }

    internal static void DispatchToUi(Action action)
    {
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

    private void ExecuteReconnect() => _ = ReconnectAsync();

    private void ExecuteReset() => _ = ResetAsync();

    private bool CanReconnect() => !_disposed && !_busy && _hardware.CanReconnect;

    private bool CanReset() => !_disposed && !_busy && _hardware.CanReset;

    private void Attach()
    {
        if (_listening || _disposed)
        {
            return;
        }

        _hardware.StateChanged += _hardwareChangedHandler;
        _engine.StateChanged += _engineChangedHandler;
        _motion.ConnectionStateChanged += _connectionChangedHandler;
        _listening = true;
    }

    private void Detach()
    {
        if (!_listening)
        {
            return;
        }

        _hardware.StateChanged -= _hardwareChangedHandler;
        _engine.StateChanged -= _engineChangedHandler;
        _motion.ConnectionStateChanged -= _connectionChangedHandler;
        _listening = false;
    }

    private void RefreshFromBackend()
    {
        if (_disposed)
        {
            return;
        }

        ConnectionStatus = _hardware.StatusText;
        ConfigDirectory = _hardware.ConfigDirectory;
        Machine = _hardware.MachineDisplay;
        Board = _hardware.AdapterName;
        AxisCount = _hardware.AxisCount.ToString();
        SafetyOptions = _hardware.SafetyOptions;
        StatusDetail = _hardware.DetailText;
        RaisePropertyChanged(nameof(HasStatusDetail));
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        ReconnectCommand.RaiseCanExecuteChanged();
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
}
