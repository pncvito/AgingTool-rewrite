using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Debug;

public sealed class DebugModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IDebugService, DebugService>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}

/// <summary>组合根占位。手动调试在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class DebugService : IDebugService
{
    public DebugGate GetGate() => throw Pending();

    public SoftTravelCheck CheckSoftTravel(string axisName, double targetPosition) => throw Pending();

    public Task<OperationResult> HomeAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> SetZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> ClearFaultAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> ClearAllFaultsAsync(CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> EnableAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> JogStartAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> JogStopAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> MoveRelativeAsync(
        string axisName,
        double distance,
        double velocity,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        double velocity,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> CylinderActAsync(
        string cylinderName,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> WriteOutputAsync(
        string name,
        bool on,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<FindTravelResult> FindAxisTravelAsync(
        string axisName,
        double safetyDistance = DebugDefaults.FindTravelSafetyDistance,
        double maxTravel = DebugDefaults.FindTravelMaxDistance,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    private static NotImplementedException Pending() => new("IDebugService 的业务实现尚未接入。");
}
