using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeDebugService : IDebugService
{
    public List<(string AxisName, double SafetyDistance, double MaxTravel)> FindTravelCalls { get; } = [];

    public List<(string AxisName, double Position, string SpeedName)> WaitMoves { get; } = [];

    public int StopAllCalls { get; private set; }

    public int BatchCalls { get; private set; }

    public FindTravelResult NextFindTravelResult { get; set; } = FindTravelResult.Ok(1.5, 88.25, "轴寻限位完成。");

    public Dictionary<string, FindTravelResult> FindTravelResults { get; } = new(StringComparer.Ordinal);

    public OperationResult StopAllResult { get; set; } = OperationResult.Ok();

    public OperationResult NextWaitMoveResult { get; set; } = OperationResult.Ok();

    public string? PrecheckFailure { get; set; }

    public TaskCompletionSource? FindTravelGate { get; set; }

    public TaskCompletionSource? SafetyMoveGate { get; set; }

    public DebugGate GetGate() => new() { MotionAllowed = true, OutputAllowed = true };

    public SoftTravelCheck CheckSoftTravel(string axisName, double targetPosition) => SoftTravelCheck.Inside;

    public Task<OperationResult> HomeAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> SetZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> ClearFaultAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> ClearAllFaultsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> EnableAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> JogStartAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> JogStopAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> MoveRelativeAsync(
        string axisName,
        double distance,
        double velocity,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        double velocity,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> MoveAbsoluteAndWaitAsync(
        string axisName,
        double position,
        string speedName,
        CancellationToken cancellationToken = default)
    {
        WaitMoves.Add((axisName, position, speedName));
        return Task.FromResult(NextWaitMoveResult);
    }

    public Task<OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default)
    {
        StopAllCalls++;
        FindTravelGate?.TrySetCanceled(cancellationToken);
        SafetyMoveGate?.TrySetCanceled(cancellationToken);
        return Task.FromResult(StopAllResult);
    }

    public Task<OperationResult> CylinderExtendAsync(string cylinderName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> CylinderRetractAsync(string cylinderName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> WriteOutputAsync(string name, bool on, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public async Task<FindTravelResult> FindAxisTravelAsync(
        string axisName,
        double safetyDistance = DebugDefaults.FindTravelSafetyDistance,
        double maxTravel = DebugDefaults.FindTravelMaxDistance,
        CancellationToken cancellationToken = default)
    {
        FindTravelCalls.Add((axisName, safetyDistance, maxTravel));
        if (FindTravelGate is not null)
        {
            await FindTravelGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (FindTravelResults.TryGetValue(axisName, out var mapped))
        {
            return mapped;
        }

        return NextFindTravelResult;
    }

    public async Task<FindTravelBatchResult> RunFindTravelBatchAsync(
        FindTravelBatchRequest request,
        Action<FindTravelAxisResult>? axisFound = null,
        CancellationToken cancellationToken = default)
    {
        BatchCalls++;
        if (!string.IsNullOrWhiteSpace(PrecheckFailure))
        {
            return FindTravelBatchResult.Fail(PrecheckFailure);
        }

        var completed = new List<FindTravelAxisResult>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var step in request.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pending = step.Targets.Any(target => !done.Contains(target.AxisName));
                if (pending)
                {
                    foreach (var safe in step.SafetyAxes)
                    {
                        if (SafetyMoveGate is not null)
                        {
                            await SafetyMoveGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                        }

                        var moved = await MoveAbsoluteAndWaitAsync(
                                safe.AxisName,
                                safe.SafePos,
                                safe.SpeedName,
                                cancellationToken)
                            .ConfigureAwait(false);
                        if (!moved.Success)
                        {
                            return FindTravelBatchResult.Fail(moved.Message, completed);
                        }
                    }
                }

                foreach (var target in step.Targets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!done.Add(target.AxisName))
                    {
                        continue;
                    }

                    var found = await FindAxisTravelAsync(
                            target.AxisName,
                            request.SafetyDistance,
                            request.MaxTravel,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!found.Success || found.Min is null || found.Max is null)
                    {
                        return FindTravelBatchResult.Fail(
                            string.IsNullOrWhiteSpace(found.Message) ? "寻限位失败。" : found.Message,
                            completed);
                    }

                    var axis = new FindTravelAxisResult
                    {
                        AxisName = target.AxisName,
                        Start = found.Min.Value,
                        End = found.Max.Value,
                    };
                    var returned = await MoveAbsoluteAndWaitAsync(
                            target.AxisName,
                            axis.Start,
                            target.SpeedName,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!returned.Success)
                    {
                        return FindTravelBatchResult.Fail(returned.Message, completed);
                    }

                    completed.Add(axis);
                    axisFound?.Invoke(axis);
                }
            }

            return FindTravelBatchResult.Ok(completed);
        }
        catch (OperationCanceledException)
        {
            return FindTravelBatchResult.Fail("寻限位已停止。", completed, stopped: true);
        }
    }
}
