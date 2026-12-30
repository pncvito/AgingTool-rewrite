using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeAgingEngine : IAgingEngine
{
    public AgingEngineState State { get; set; } = AgingEngineState.Idle;

    public bool IsHoming { get; set; }

    public string? ActiveRunId { get; set; }

    public TaskCompletionSource? StopGate { get; set; }

    public AgingRunData Current { get; } = new();

    public int StartCalls { get; private set; }

    public int StopCalls { get; private set; }

    public int LastStopThreadId { get; private set; }

    public int PreventStartCalls { get; private set; }

    public bool StartPrevented { get; private set; }

    public int HomeCalls { get; private set; }

    public OperationResult StartResult { get; set; } = OperationResult.Ok();

    public OperationResult StopResult { get; set; } = OperationResult.Ok();

    public OperationResult HomeResult { get; set; } = OperationResult.Ok();

    public event Action<AgingEngineState>? StateChanged;

    public event Action<AgingRunData>? ProgressUpdated;

    public event Action<RunEvent>? RunLog;

    public void PreventStartOnExit()
    {
        PreventStartCalls++;
        StartPrevented = true;
    }

    public Task<OperationResult> StartAsync(CancellationToken cancellationToken = default)
    {
        StartCalls++;
        if (StartPrevented)
        {
            return Task.FromResult(OperationResult.Fail("程序正在退出，不能开始老化。"));
        }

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

    public async Task<OperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        StopCalls++;
        LastStopThreadId = Environment.CurrentManagedThreadId;
        if (StopGate is not null)
        {
            await StopGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!StopResult.Success)
        {
            return StopResult;
        }

        IsHoming = false;
        SetState(AgingEngineState.Stopped);
        return StopResult;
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
