using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeDebugService : IDebugService
{
    public bool IsHoming { get; set; }

    public bool IsFindingTravel { get; set; }

    public DebugGate Gate { get; set; } = new()
    {
        MotionAllowed = true,
        OutputAllowed = true,
    };

    public SoftTravelCheck SoftTravel { get; set; } = SoftTravelCheck.Inside;

    public OperationResult NextResult { get; set; } = OperationResult.Ok();

    public FindTravelResult NextFindResult { get; set; } = FindTravelResult.Ok(0, 10, "寻限位完成。");

    public TaskCompletionSource? MoveGate { get; set; }

    public int GetGateCalls { get; private set; }

    public int CheckSoftTravelCalls { get; private set; }

    public string? LastSoftTravelAxis { get; private set; }

    public double LastSoftTravelTarget { get; private set; }

    public List<string> HomeCalls { get; } = [];

    public List<(string Axis, bool Persist)> SetZeroCalls { get; } = [];

    public List<string> ClearFaultCalls { get; } = [];

    public int ClearAllFaultsCalls { get; private set; }

    public List<string> EnableCalls { get; } = [];

    public List<(string Axis, JogDirection Direction, double Velocity)> JogStartCalls { get; } = [];

    public List<string> JogStopCalls { get; } = [];

    public List<(string Axis, double Distance, double Velocity)> RelativeCalls { get; } = [];

    public List<(string Axis, double Position, double Velocity)> AbsoluteCalls { get; } = [];

    public int StopAllCalls { get; private set; }

    public List<string> CylinderExtendCalls { get; } = [];

    public List<string> CylinderRetractCalls { get; } = [];

    public List<string> CylinderActCalls { get; } = [];

    public List<(string Name, bool On)> WriteOutputCalls { get; } = [];

    public List<string> FindTravelCalls { get; } = [];

    public DebugGate GetGate()
    {
        GetGateCalls++;
        return Gate;
    }

    public SoftTravelCheck CheckSoftTravel(string axisName, double targetPosition)
    {
        CheckSoftTravelCalls++;
        LastSoftTravelAxis = axisName;
        LastSoftTravelTarget = targetPosition;
        return SoftTravel;
    }

    public Task<OperationResult> HomeAsync(string axisName, CancellationToken cancellationToken = default)
    {
        HomeCalls.Add(axisName);
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> SetZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default)
    {
        SetZeroCalls.Add((axisName, persistAxisJson));
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> ClearFaultAsync(string axisName, CancellationToken cancellationToken = default)
    {
        ClearFaultCalls.Add(axisName);
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> ClearAllFaultsAsync(CancellationToken cancellationToken = default)
    {
        ClearAllFaultsCalls++;
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> EnableAsync(string axisName, CancellationToken cancellationToken = default)
    {
        EnableCalls.Add(axisName);
        return Task.FromResult(NextResult);
    }

    public TaskCompletionSource? JogStartGate { get; set; }

    public Queue<TaskCompletionSource> JogStartGates { get; } = new();

    public async Task<OperationResult> JogStartAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default)
    {
        JogStartCalls.Add((axisName, direction, velocity));
        if (JogStartGates.Count > 0)
        {
            await JogStartGates.Dequeue().Task.ConfigureAwait(true);
        }
        else if (JogStartGate is not null)
        {
            await JogStartGate.Task.ConfigureAwait(true);
        }

        return NextResult;
    }

    public Task<OperationResult> JogStopAsync(string axisName, CancellationToken cancellationToken = default)
    {
        JogStopCalls.Add(axisName);
        return Task.FromResult(OperationResult.Ok());
    }

    public Task<OperationResult> MoveRelativeAsync(
        string axisName,
        double distance,
        double velocity,
        CancellationToken cancellationToken = default)
    {
        RelativeCalls.Add((axisName, distance, velocity));
        return Task.FromResult(NextResult);
    }

    public async Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        double velocity,
        CancellationToken cancellationToken = default)
    {
        AbsoluteCalls.Add((axisName, position, velocity));
        if (MoveGate is not null)
        {
            await MoveGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return NextResult;
    }

    public Task<OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default)
    {
        StopAllCalls++;
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> CylinderExtendAsync(string cylinderName, CancellationToken cancellationToken = default)
    {
        CylinderExtendCalls.Add(cylinderName);
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> CylinderRetractAsync(string cylinderName, CancellationToken cancellationToken = default)
    {
        CylinderRetractCalls.Add(cylinderName);
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default)
    {
        CylinderActCalls.Add(cylinderName);
        return Task.FromResult(NextResult);
    }

    public Task<OperationResult> WriteOutputAsync(
        string name,
        bool on,
        CancellationToken cancellationToken = default)
    {
        WriteOutputCalls.Add((name, on));
        return Task.FromResult(NextResult);
    }

    public Task<FindTravelResult> FindAxisTravelAsync(
        string axisName,
        double safetyDistance = DebugDefaults.FindTravelSafetyDistance,
        double maxTravel = DebugDefaults.FindTravelMaxDistance,
        CancellationToken cancellationToken = default)
    {
        FindTravelCalls.Add(axisName);
        return Task.FromResult(NextFindResult);
    }
}
