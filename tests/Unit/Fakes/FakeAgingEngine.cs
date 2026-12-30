using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Tests.Fakes;

/// <summary>记录 SafetyMonitor 对老化引擎的调用。不跑真实状态机。</summary>
internal sealed class FakeAgingEngine : IAgingEngine
{
    public AgingEngineState State { get; set; } = AgingEngineState.Idle;

    public bool IsHoming { get; set; }

    public string? ActiveRunId { get; set; }

    public AgingRunData Current { get; } = new();

    public List<string> Calls { get; } = [];

    public List<string> AbortReasons { get; } = [];

    /// <summary>非空时 <see cref="AbortAsync"/> 等到该任务完成才返回，用来确认扫描循环不被会话退出堵住。</summary>
    public TaskCompletionSource? AbortHold { get; set; }

    /// <summary>非空时 <see cref="StopAsync"/> 等到该任务完成才返回。</summary>
    public TaskCompletionSource? StopHold { get; set; }

#pragma warning disable CS0067
    public event Action<AgingEngineState>? StateChanged;

    public event Action<AgingRunData>? ProgressUpdated;

    public event Action<RunEvent>? RunLog;
#pragma warning restore CS0067

    public Task<OperationResult> StartAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(StartAsync));
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> PauseAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(PauseAsync));
        State = AgingEngineState.Paused;
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> ResumeAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(ResumeAsync));
        if (State == AgingEngineState.Paused)
        {
            State = AgingEngineState.Running;
        }

        return Task.FromResult(OperationResult.Ok());
    }

    public async Task<OperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(StopAsync));
        if (StopHold is not null)
        {
            await StopHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        State = AgingEngineState.Stopped;
        return OperationResult.Ok();
    }

    public async Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(AbortAsync));
        AbortReasons.Add(reason);
        if (AbortHold is not null)
        {
            await AbortHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        State = AgingEngineState.Faulted;
        return OperationResult.Ok();
    }

    public Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(HomeAgingAxesAsync));
        return Task.FromResult(OperationResult.Ok());
    }
}
