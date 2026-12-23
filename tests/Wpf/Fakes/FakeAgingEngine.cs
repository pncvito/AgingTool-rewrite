using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeAgingEngine : IAgingEngine
{
    public AgingEngineState State { get; set; } = AgingEngineState.Idle;

    public string? ActiveRunId { get; set; }

    public AgingRunData Current { get; } = new();

    public int StartCalls { get; private set; }

    public int StopCalls { get; private set; }

    public int HomeCalls { get; private set; }

    public OperationResult StartResult { get; set; } = OperationResult.Ok();

    public OperationResult StopResult { get; set; } = OperationResult.Ok();

    public OperationResult HomeResult { get; set; } = OperationResult.Ok();

    public event Action<AgingEngineState>? StateChanged;

    public event Action<AgingRunData>? ProgressUpdated;

    public event Action<RunEvent>? RunLog;

    public Task<OperationResult> StartAsync(CancellationToken cancellationToken = default)
    {
        StartCalls++;
        if (!StartResult.Success)
        {
            return Task.FromResult(StartResult);
        }

        SetState(AgingEngineState.Running);
        ProgressUpdated?.Invoke(Current);
        RunLog?.Invoke(new RunEvent
        {
            Time = DateTime.Now,
            Level = "Information",
            Message = "开始老化。",
        });
        return Task.FromResult(StartResult);
    }

    public Task<OperationResult> PauseAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> ResumeAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        if (!StopResult.Success)
        {
            return Task.FromResult(StopResult);
        }

        SetState(AgingEngineState.Stopped);
        return Task.FromResult(StopResult);
    }

    public Task<OperationResult> AbortAsync(string reason, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> HomeAgingAxesAsync(CancellationToken cancellationToken = default)
    {
        HomeCalls++;
        return Task.FromResult(HomeResult);
    }

    public void SetState(AgingEngineState state)
    {
        State = state;
        Current.State = state;
        StateChanged?.Invoke(state);
    }
}
