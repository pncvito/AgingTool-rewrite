using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeDebugService : IDebugService
{
    public List<(string AxisName, double SafetyDistance, double MaxTravel)> FindTravelCalls { get; } = [];

    public int StopAllCalls { get; private set; }

    public FindTravelResult NextFindTravelResult { get; set; } = FindTravelResult.Ok(1.5, 88.25, "轴寻限位完成。");

    public Dictionary<string, FindTravelResult> FindTravelResults { get; } = new(StringComparer.Ordinal);

    public OperationResult StopAllResult { get; set; } = OperationResult.Ok();

    public TaskCompletionSource? FindTravelGate { get; set; }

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

    public Task<OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default)
    {
        StopAllCalls++;
        FindTravelGate?.TrySetCanceled(cancellationToken);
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
}
