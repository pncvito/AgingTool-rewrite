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

    public Task<OperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(StopAsync));
        State = AgingEngineState.Stopped;
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(AbortAsync));
        AbortReasons.Add(reason);
        State = AgingEngineState.Faulted;
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(HomeAgingAxesAsync));
        return Task.FromResult(OperationResult.Ok());
    }
}
