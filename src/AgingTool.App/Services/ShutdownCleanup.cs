using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Kernel;

namespace AgingTool.App.Services;

/// <summary>
/// 每次退出都走同一套收尾：禁止再启动老化，停止老化，取消复位/连接/回零/寻限位，
/// 已连接时全轴急停，停止后台服务，再断开板卡。各步有时限，失败不阻止退出。
/// </summary>
public sealed class ShutdownCleanup
{
    public static readonly TimeSpan AgingStopWait = TimeSpan.FromSeconds(AgingLimits.HomeTimeoutSeconds);

    public static readonly TimeSpan HostStopWait = TimeSpan.FromSeconds(15);

    public static readonly TimeSpan MotionCommandWait = TimeSpan.FromSeconds(15);

    public static readonly TimeSpan OverallWait =
        AgingStopWait
        + HardwareConnectionService.ResetWait
        + HardwareConnectionService.ConnectWait
        + HardwareConnectionService.MotionJobWait
        + MotionCommandWait
        + HostStopWait
        + MotionCommandWait;

    private readonly HardwareConnectionService _hardware;
    private readonly IAgingEngine _aging;
    private readonly IMotionAdapter _motion;
    private readonly BackgroundServiceOrchestrator _orchestrator;
    private readonly Action<string, Exception?>? _log;
    private readonly TimeSpan _agingStopWait;
    private readonly TimeSpan _hostStopWait;
    private readonly TimeSpan _motionCommandWait;
    private int _started;

    public ShutdownCleanup(
        HardwareConnectionService hardware,
        IAgingEngine aging,
        IMotionAdapter motion,
        BackgroundServiceOrchestrator orchestrator,
        Action<string, Exception?>? log = null,
        TimeSpan? agingStopWait = null,
        TimeSpan? hostStopWait = null,
        TimeSpan? motionCommandWait = null)
    {
        _hardware = hardware ?? throw new ArgumentNullException(nameof(hardware));
        _aging = aging ?? throw new ArgumentNullException(nameof(aging));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _orchestrator = orchestrator ?? throw new ArgumentNullException(nameof(orchestrator));
        _log = log;
        _agingStopWait = agingStopWait ?? AgingStopWait;
        _hostStopWait = hostStopWait ?? HostStopWait;
        _motionCommandWait = motionCommandWait ?? MotionCommandWait;
    }

    public Task RunAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return Task.CompletedTask;
        }

        _hardware.PreventAgingStartOnExit();
        return Task.Run(RunCoreAsync);
    }

    private async Task RunCoreAsync()
    {
        try
        {
            await _aging.StopAsync().WaitAsync(_agingStopWait).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log?.Invoke("退出时停止老化失败", ex);
        }

        try
        {
            await Task.WhenAll(
                    _hardware.CancelAndWaitResetAsync(),
                    _hardware.CancelAndWaitConnectAsync(),
                    _hardware.CancelAndWaitMotionJobAsync())
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log?.Invoke("退出时中断板卡连接/复位/回零/寻限位失败", ex);
        }

        try
        {
            if (_motion.IsConnected)
            {
                var stopped = await _motion.EmergencyStopAllAsync().WaitAsync(_motionCommandWait).ConfigureAwait(false);
                if (!stopped.Success && _motion.IsConnected)
                {
                    _log?.Invoke("退出时全轴急停失败：" + (_motion.LastError ?? stopped.Message), null);
                }
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke("退出时停机失败", ex);
        }

        try
        {
            await _orchestrator.StopAsync().WaitAsync(_hostStopWait).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log?.Invoke("宿主停止失败", ex);
        }

        try
        {
            await _motion.DisconnectAsync().WaitAsync(_motionCommandWait).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log?.Invoke("退出时断开板卡失败", ex);
        }
    }
}
