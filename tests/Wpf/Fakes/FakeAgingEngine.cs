using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeAgingEngine : IAgingEngine
{
    public AgingEngineState State { get; set; } = AgingEngineState.Idle;

    public string? ActiveRunId { get; set; }

    public AgingRunData Current { get; } = new();

    public int StopCalls { get; private set; }

    public event Action<AgingEngineState>? StateChanged;

    public event Action<AgingRunData>? ProgressUpdated;

    public event Action<RunEvent>? RunLog;

    public Task<OperationResult> StartAsync(CancellationToken cancellationToken = default)
    {
        State = AgingEngineState.Running;
        StateChanged?.Invoke(State);
        ProgressUpdated?.Invoke(Current);
        RunLog?.Invoke(new RunEvent());
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> PauseAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> ResumeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        State = AgingEngineState.Stopped;
        StateChanged?.Invoke(State);
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());
}
