using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Events;
using Prism.Commands;
using Prism.Events;
using Prism.Mvvm;
using Prism.Regions;

namespace AgingTool.App.ViewModels;

/// <summary>
/// 告警侧栏。绑定活动告警列表，提供消音与清除全部（SPEC FR-30–31、§5.2）。
/// 消音只停蜂鸣器，告警仍保留；三色灯由 <c>TowerLightService</c> 根据 <see cref="IAlarmService.IsMuted"/> 关闭蜂鸣。
/// 界面没有软件急停按钮，也没有暂停按钮。
/// </summary>
public sealed class AlarmPanelViewModel : BindableBase, INavigationAware, IDisposable
{
    public const string EmptyStateText = "当前没有活动告警";

    public const string MuteToastMessage = "已消音，蜂鸣器已停止。";

    public const string ClearAllToastMessage = "已清除全部告警。";

    public const string MuteFailedPrefix = "消音失败：";

    public const string ClearAllFailedPrefix = "清除告警失败：";

    private readonly IAlarmService _alarms;
    private readonly IToastService _toasts;
    private readonly IEventAggregator _events;
    private readonly Action<Action> _dispatch;
    private readonly Action _changedHandler;
    private readonly List<SubscriptionToken> _subscriptions = [];

    private bool _listening;
    private bool _disposed;
    private bool _isMuted;
    private int _activeCount;
    private string _badgeText = "0";
    private string _highestSeverityText = "";
    private string _muteStatusText = "";
    private string _statusText = EmptyStateText;

    public AlarmPanelViewModel(IAlarmService alarms, IToastService toasts, IEventAggregator events)
        : this(alarms, toasts, events, DispatchToUi)
    {
    }

    internal AlarmPanelViewModel(
        IAlarmService alarms,
        IToastService toasts,
        IEventAggregator events,
        Action<Action> dispatch)
    {
        _alarms = alarms ?? throw new ArgumentNullException(nameof(alarms));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

        MuteCommand = new DelegateCommand(ExecuteMute, CanMute);
        ClearAllCommand = new DelegateCommand(ExecuteClearAll, CanClearAll);
        _changedHandler = OnAlarmsChanged;

        StartListening();
        RefreshFromService();
    }

    public string Title { get; } = "告警";

    public string EmptyText { get; } = EmptyStateText;

    public ObservableCollection<AlarmRowViewModel> Alarms { get; } = [];

    public DelegateCommand MuteCommand { get; }

    public DelegateCommand ClearAllCommand { get; }

    public bool IsActive { get; private set; }

    public bool HasAlarms => ActiveCount > 0;

    public bool IsEmpty => !HasAlarms;

    public int ActiveCount
    {
        get => _activeCount;
        private set
        {
            if (SetProperty(ref _activeCount, value))
            {
                RaisePropertyChanged(nameof(HasAlarms));
                RaisePropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public string BadgeText
    {
        get => _badgeText;
        private set => SetProperty(ref _badgeText, value);
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set => SetProperty(ref _isMuted, value);
    }

    public string HighestSeverityText
    {
        get => _highestSeverityText;
        private set => SetProperty(ref _highestSeverityText, value);
    }

    public string MuteStatusText
    {
        get => _muteStatusText;
        private set => SetProperty(ref _muteStatusText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        ThrowIfDisposed();
        IsActive = true;
        RaisePropertyChanged(nameof(IsActive));
        StartListening();
        RefreshFromService();
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;

    public void OnNavigatedFrom(NavigationContext navigationContext)
    {
        IsActive = false;
        RaisePropertyChanged(nameof(IsActive));
    }

    /// <summary>Resume alarm subscriptions after the view reloads.</summary>
    public void OnViewLoaded()
    {
        if (_disposed)
        {
            return;
        }

        StartListening();
        RefreshFromService();
    }

    /// <summary>Drop alarm subscriptions when the view leaves the visual tree.</summary>
    public void OnViewUnloaded()
    {
        if (_disposed)
        {
            return;
        }

        StopListening();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StopListening();
        _disposed = true;
        RaiseCommands();
    }

    /// <summary>
    /// Background alarm callbacks must not touch bound collections. Production uses
    /// <see cref="DispatchToUi"/> so updates run on the WPF dispatcher via BeginInvoke.
    /// </summary>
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

    private void ExecuteMute()
    {
        if (!CanMute())
        {
            return;
        }

        try
        {
            _alarms.Mute();
            RefreshFromService();
            if (_alarms.IsMuted)
            {
                _toasts.Show(MuteToastMessage, ToastKind.Success);
            }
        }
        catch (Exception ex)
        {
            var message = MuteFailedPrefix + ex.Message;
            StatusText = message;
            _toasts.Show(message, ToastKind.Error);
        }
    }

    private void ExecuteClearAll()
    {
        if (!CanClearAll())
        {
            return;
        }

        try
        {
            _alarms.ClearAll();
            RefreshFromService();
            if (_alarms.Active.Count == 0)
            {
                _toasts.Show(ClearAllToastMessage, ToastKind.Success);
            }
        }
        catch (Exception ex)
        {
            var message = ClearAllFailedPrefix + ex.Message;
            StatusText = message;
            _toasts.Show(message, ToastKind.Error);
        }
    }

    private bool CanMute() => !_disposed && HasAlarms && !IsMuted;

    private bool CanClearAll() => !_disposed && HasAlarms;

    private void OnAlarmsChanged() => Dispatch(RefreshFromService);

    private void OnAlarmChangedEvent(AlarmChangedEvent payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Dispatch(RefreshFromService);
    }

    private void StartListening()
    {
        if (_disposed || _listening)
        {
            return;
        }

        _alarms.Changed += _changedHandler;
        var token = _events.GetEvent<PubSubEvent<AlarmChangedEvent>>().Subscribe(
            OnAlarmChangedEvent,
            ThreadOption.PublisherThread,
            keepSubscriberReferenceAlive: true);
        _subscriptions.Add(token);
        _listening = true;
    }

    private void StopListening()
    {
        if (!_listening)
        {
            return;
        }

        _alarms.Changed -= _changedHandler;
        foreach (var token in _subscriptions)
        {
            token.Dispose();
        }

        _subscriptions.Clear();
        _listening = false;
    }

    private void RefreshFromService()
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = _alarms.Active;
        Alarms.Clear();
        foreach (var alarm in snapshot)
        {
            Alarms.Add(new AlarmRowViewModel(alarm));
        }

        ActiveCount = snapshot.Count;
        BadgeText = snapshot.Count.ToString(CultureInfo.InvariantCulture);
        IsMuted = _alarms.IsMuted;
        HighestSeverityText = _alarms.HighestSeverity is { } highest
            ? AlarmRowViewModel.FormatSeverity(highest)
            : "";
        MuteStatusText = IsMuted ? "已消音" : "";
        StatusText = snapshot.Count == 0
            ? EmptyStateText
            : IsMuted
                ? "活动告警 " + BadgeText + "，已消音"
                : "活动告警 " + BadgeText;
        RaiseCommands();
    }

    private void RaiseCommands()
    {
        MuteCommand.RaiseCanExecuteChanged();
        ClearAllCommand.RaiseCanExecuteChanged();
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
