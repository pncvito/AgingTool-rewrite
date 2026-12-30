using AgingTool.Shared.Contracts;

namespace AgingTool.Shared.Contracts.Motion;

/// <summary>
/// 板卡连接、轴、气缸和 IO。实现必须把驱动调用串行化。
/// 这里不做老化互锁，也不做开门限速；那些在 <c>IDebugService</c>。
/// 复位期间 <see cref="ConnectionState"/> 为 <see cref="MotionConnectionState.Resetting"/>，视为未连接。
/// </summary>
public interface IMotionAdapter
{
    MotionConnectionState ConnectionState { get; }

    bool IsConnected => ConnectionState == MotionConnectionState.Connected;

    string? LastError { get; }

    /// <summary>安全输入配置不完整时的原因，完整时为 null。</summary>
    string? SafetyConfigWarning { get; }

    MotionConfigProjection Config { get; }

    /// <summary>启动时已读取的配置投影。未连接时仍可用于侧栏显示机台、轴数和安全选项。</summary>
    MotionConfigProjection LoadedConfig => Config;

    /// <summary>
    /// <c>MC.json</c> 的 <c>AutoOpen</c>。缺省 true；只有显式 false 才跳过启动后自动连接。
    /// 配置不可用时为 false，避免对缺省真机目录发起连接。
    /// </summary>
    bool AutoOpen => false;

    event Action<MotionConnectionState>? ConnectionStateChanged;

    Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 取消进行中的板卡复位。适配器不支持取消时为空操作，退出确认后仍允许继续退出。
    /// </summary>
    void CancelReset()
    {
    }

    /// <summary>
    /// 取消进行中的板卡连接。适配器不支持取消时为空操作。
    /// </summary>
    void CancelConnect()
    {
    }

    /// <summary>
    /// 一次通讯检查。连续 <see cref="MotionLimits.LinkFailLimit"/> 次失败则关闭板卡、清除回零标志并写入 <see cref="LastError"/>。
    /// 未连接时不做任何事。
    /// </summary>
    void PulseHeartbeat();

    AxisStatus? GetAxisStatus(string axisName);

    IReadOnlyList<AxisStatus> ReadAxisStatuses();

    string? GetAxisError(string axisName);

    Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default);

    /// <summary>使能，同时清报警。</summary>
    Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 回零并等待完成，超时 <see cref="MotionLimits.HomeTimeoutSeconds"/> 秒。
    /// 失败、取消或急停时不得把 <see cref="AxisStatus.IsHomed"/> 写成 true，也不得写坐标。
    /// </summary>
    Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default);

    /// <summary>按给定顺序成批回零。任一根失败则停止后续轴。</summary>
    Task<OperationResult> HomeAxesAsync(
        IReadOnlyList<string> axisNames,
        CancellationToken cancellationToken = default);

    /// <summary>回零一个轴组里的轴，组内顺序与配置投影一致。</summary>
    Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default);

    bool IsAxisHomed(string axisName);

    /// <summary>清除轴的指令位置。不写 Axis.Json。</summary>
    Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 设零点。只有绝对值编码器轴可以执行。
    /// <paramref name="persistAxisJson"/> 为 true 时，写回 Axis.Json 之前先在硬件配置目录的 Backup 中留下备份：保留首次原始文件和最近 10 份。
    /// </summary>
    Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default);

    /// <summary>按速度档名做绝对运动。<paramref name="waitForInPosition"/> 为 false 时只下发。</summary>
    Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        string speedName,
        bool waitForInPosition,
        CancellationToken cancellationToken = default);

    Task<OperationResult> MoveAbsoluteAtVelocityAsync(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default);

    Task<OperationResult> MoveRelativeAtVelocityAsync(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default);

    Task<OperationResult> JogAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 减速停该轴。等待到位时，状态连续读失败 <see cref="MotionLimits.StatusReadFailureLimit"/> 次则停轴并失败。
    /// 无法确认停稳时抛出 <see cref="AxisStopUnconfirmedException"/>。
    /// </summary>
    Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default);

    Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default);

    /// <summary>全轴急停。停不稳或减速停被拒绝时走这条，不自动回起点。</summary>
    Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default);

    CylinderStatus? GetCylinderStatus(string cylinderName);

    IReadOnlyList<CylinderStatus> ReadCylinderStatuses();

    string? GetCylinderError(string cylinderName);

    /// <summary>伸出。<paramref name="waitForSensor"/> 为 true 时等待到位，超时 <see cref="MotionLimits.CylinderTimeoutSeconds"/> 秒。</summary>
    Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default);

    Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default);

    /// <summary>一次伸出再缩回，传感器等待超时 <see cref="MotionLimits.CylinderTimeoutSeconds"/> 秒。</summary>
    Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default);

    /// <summary>关闭全部气缸输出。</summary>
    Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default);

    /// <summary>寻轴的软限位。安全距离与最大寻找行程由调用方给出。</summary>
    Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default);

    /// <summary>未连接或读失败时，采样的 <see cref="SafetySample.ReadFailed"/> 为 true，不抛异常。</summary>
    SafetySample ReadSafetySample();

    bool? ReadDi(string name);

    bool? ReadDo(string name);

    IReadOnlyList<IoSample> ReadDigitalInputs();

    IReadOnlyList<IoSample> ReadDigitalOutputs();

    /// <summary>直接写输出，不检查互锁，也不拒绝屏蔽输出。</summary>
    Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default);
}
