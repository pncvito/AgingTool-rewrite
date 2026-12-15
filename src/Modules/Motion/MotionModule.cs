using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Motion;

public sealed class MotionModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton<IMotionAdapter, MotionAdapter>();
        containerRegistry.RegisterSingleton<IAxisTravelStore, AxisTravelStore>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}

/// <summary>组合根占位。软行程读写在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class AxisTravelStore : IAxisTravelStore
{
    public IReadOnlyDictionary<string, AxisTravel> Load() => throw Pending();

    public Task<OperationResult> SaveAxisAsync(
        string axisName,
        AxisTravel travel,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    private static NotImplementedException Pending() => new("IAxisTravelStore 的业务实现尚未接入。");
}

/// <summary>组合根占位。板卡适配在后续任务实现前，调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class MotionAdapter : IMotionAdapter
{
    public MotionConnectionState ConnectionState => throw Pending();

    public string? LastError => throw Pending();

    public string? SafetyConfigWarning => throw Pending();

    public MotionConfigProjection Config => throw Pending();

#pragma warning disable CS0067
    public event Action<MotionConnectionState>? ConnectionStateChanged;
#pragma warning restore CS0067

    public Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default) => throw Pending();

    public void PulseHeartbeat() => throw Pending();

    public AxisStatus? GetAxisStatus(string axisName) => throw Pending();

    public IReadOnlyList<AxisStatus> ReadAxisStatuses() => throw Pending();

    public string? GetAxisError(string axisName) => throw Pending();

    public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> HomeAxesAsync(
        IReadOnlyList<string> axisNames,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default) =>
        throw Pending();

    public bool IsAxisHomed(string axisName) => throw Pending();

    public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        string speedName,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> MoveAbsoluteAtVelocityAsync(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> MoveRelativeAtVelocityAsync(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> JogAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default) =>
        throw Pending();

    public CylinderStatus? GetCylinderStatus(string cylinderName) => throw Pending();

    public IReadOnlyList<CylinderStatus> ReadCylinderStatuses() => throw Pending();

    public string? GetCylinderError(string cylinderName) => throw Pending();

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default) =>
        throw Pending();

    public Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default) => throw Pending();

    public Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    public SafetySample ReadSafetySample() => throw Pending();

    public bool? ReadDi(string name) => throw Pending();

    public bool? ReadDo(string name) => throw Pending();

    public IReadOnlyList<IoSample> ReadDigitalInputs() => throw Pending();

    public IReadOnlyList<IoSample> ReadDigitalOutputs() => throw Pending();

    public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default) =>
        throw Pending();

    private static NotImplementedException Pending() => new("IMotionAdapter 的业务实现尚未接入。");
}
