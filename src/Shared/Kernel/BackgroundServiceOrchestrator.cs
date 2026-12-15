using System.Runtime.ExceptionServices;

namespace AgingTool.Shared.Kernel;

/// <summary>
/// Starts registered background services in registration order and stops them in reverse order.
/// When a start fails, later services are not started and services that did start are stopped in reverse.
/// A service whose stop throws stays registered as running so a later stop can retry it.
/// </summary>
public sealed class BackgroundServiceOrchestrator : IBackgroundServiceRegistry
{
    private readonly object _gate = new();
    private readonly List<IBackgroundService> _registered = [];
    private readonly List<IBackgroundService> _started = [];
    private RunState _state = RunState.Idle;

    public IReadOnlyList<IBackgroundService> Services
    {
        get
        {
            lock (_gate)
            {
                return _registered.ToArray();
            }
        }
    }

    public void Register(IBackgroundService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        lock (_gate)
        {
            if (_state != RunState.Idle)
            {
                throw new InvalidOperationException("后台服务只能在停止状态下登记。");
            }

            foreach (var existing in _registered)
            {
                if (ReferenceEquals(existing, service))
                {
                    throw new InvalidOperationException("该后台服务已经登记。");
                }
            }

            _registered.Add(service);
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        IBackgroundService[] snapshot;
        lock (_gate)
        {
            if (_state != RunState.Idle)
            {
                throw new InvalidOperationException(StartRejectedMessage(_state));
            }

            _state = RunState.Starting;
            snapshot = _registered.ToArray();
        }

        var startedNow = new List<IBackgroundService>(snapshot.Length);
        Exception? startFailure = null;
        try
        {
            foreach (var service in snapshot)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await service.StartAsync(cancellationToken).ConfigureAwait(false);
                startedNow.Add(service);
            }
        }
        catch (Exception ex)
        {
            startFailure = ex;
        }

        if (startFailure is null)
        {
            lock (_gate)
            {
                _started.AddRange(startedNow);
                _state = RunState.Running;
            }

            return;
        }

        var stopFailures = await StopInReverseAsync(startedNow, CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
        {
            _started.Clear();
            _started.AddRange(startedNow);
            _state = _started.Count == 0 ? RunState.Idle : RunState.Running;
        }

        if (stopFailures.Count == 0)
        {
            ExceptionDispatchInfo.Capture(startFailure).Throw();
        }

        var aggregated = new List<Exception>(1 + stopFailures.Count) { startFailure };
        aggregated.AddRange(stopFailures);
        throw new AggregateException(aggregated);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        List<IBackgroundService> started;
        lock (_gate)
        {
            if (_state == RunState.Idle)
            {
                return;
            }

            if (_state != RunState.Running)
            {
                throw new InvalidOperationException("后台服务正在启停，不能停止。");
            }

            _state = RunState.Stopping;
            started = _started.ToList();
        }

        var failures = await StopInReverseAsync(started, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _started.Clear();
            _started.AddRange(started);
            _state = _started.Count == 0 ? RunState.Idle : RunState.Running;
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(failures);
        }
    }

    /// <summary>
    /// Stops <paramref name="started"/> from last to first. Services that stop successfully are removed.
    /// Services that throw stay in the list, in their original relative order.
    /// </summary>
    private static async Task<List<Exception>> StopInReverseAsync(
        List<IBackgroundService> started,
        CancellationToken cancellationToken)
    {
        var failures = new List<Exception>();
        var survivors = new List<IBackgroundService>();
        for (var index = started.Count - 1; index >= 0; index--)
        {
            var service = started[index];
            try
            {
                await service.StopAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failures.Add(ex);
                survivors.Add(service);
            }
        }

        survivors.Reverse();
        started.Clear();
        started.AddRange(survivors);
        return failures;
    }

    private static string StartRejectedMessage(RunState state) => state switch
    {
        RunState.Running => "后台服务已经启动。",
        RunState.Starting => "后台服务正在启动。",
        RunState.Stopping => "后台服务正在停止。",
        _ => "后台服务当前不能启动。",
    };

    private enum RunState
    {
        Idle,
        Starting,
        Running,
        Stopping,
    }
}
