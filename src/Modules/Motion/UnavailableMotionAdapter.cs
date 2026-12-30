using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Modules.Motion;

/// <summary>
/// 配置缺失、hardware.json 无效、或雷赛 DLL 无法加载时使用。
/// 不会改连缺省目录上的真机（SPEC AC-27.2、§10#2）。
/// </summary>
public sealed class UnavailableMotionAdapter : IMotionAdapter
{
    private static readonly MotionConfigProjection Empty = new();

    public UnavailableMotionAdapter(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        LastError = reason;
    }

    public MotionConnectionState ConnectionState => MotionConnectionState.Disconnected;

    public string? LastError { get; }

    public string? SafetyConfigWarning => LastError;

    public MotionConfigProjection Config => Empty;

    public MotionConfigProjection LoadedConfig => Empty;

    public bool AutoOpen => false;

#pragma warning disable CS0067
    public event Action<MotionConnectionState>? ConnectionStateChanged;
#pragma warning restore CS0067

    public Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public void PulseHeartbeat()
    {
    }

    public AxisStatus? GetAxisStatus(string axisName) => null;

    public IReadOnlyList<AxisStatus> ReadAxisStatuses() => [];

    public string? GetAxisError(string axisName) => LastError;

    public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> HomeAxesAsync(
        IReadOnlyList<string> axisNames,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public bool IsAxisHomed(string axisName) => false;

    public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        string speedName,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> MoveAbsoluteAtVelocityAsync(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> MoveRelativeAtVelocityAsync(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> JogAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public CylinderStatus? GetCylinderStatus(string cylinderName) => null;

    public IReadOnlyList<CylinderStatus> ReadCylinderStatuses() => [];

    public string? GetCylinderError(string cylinderName) => LastError;

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    public SafetySample ReadSafetySample() => new() { ReadFailed = true };

    public bool? ReadDi(string name) => null;

    public bool? ReadDo(string name) => null;

    public IReadOnlyList<IoSample> ReadDigitalInputs() => [];

    public IReadOnlyList<IoSample> ReadDigitalOutputs() => [];

    public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default) =>
        Task.FromResult(Fail());

    private OperationResult Fail() => OperationResult.Fail(LastError ?? "板卡不可用。");
}
