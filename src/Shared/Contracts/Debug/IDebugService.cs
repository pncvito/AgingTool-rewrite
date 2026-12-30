using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Shared.Contracts.Debug;

public enum SoftTravelCheck
{
    /// <summary>有记录且目标在 Min 与 Max 之内，或该轴没有记录。</summary>
    Inside = 0,

    NotRecorded = 1,

    Outside = 2,

    /// <summary>软行程文件损坏或不可读。调用方不得把它当成未越界。</summary>
    Unreadable = 3,
}

/// <summary>手动操作当前能不能做。停止和状态读取不受 <see cref="MotionAllowed"/> 限制。</summary>
public sealed record DebugGate
{
    public bool MotionAllowed { get; init; }

    public bool OutputAllowed { get; init; }

    /// <summary>门或光栅遮挡且对应检测启用。</summary>
    public bool SpeedLimited { get; init; }

    public string? Message { get; init; }
}

public static class DebugDefaults
{
    public const double FindTravelSafetyDistance = 2;

    public const double FindTravelMaxDistance = 1000;
}

public sealed record FindTravelResult
{
    public bool Success { get; init; }

    public string Message { get; init; } = "";

    public double? Min { get; init; }

    public double? Max { get; init; }

    /// <summary>写入配方起点。已按原软件四舍五入到 3 位小数。</summary>
    public double? Start { get; init; }

    /// <summary>写入配方终点。已按原软件四舍五入到 3 位小数。</summary>
    public double? End { get; init; }

    public static FindTravelResult Ok(double min, double max, string message = "") =>
        Ok(min, max, min, max, message);

    public static FindTravelResult Ok(double min, double max, double start, double end, string message = "") =>
        new()
        {
            Success = true,
            Min = min,
            Max = max,
            Start = start,
            End = end,
            Message = message,
        };

    public static FindTravelResult Fail(string message) => new() { Message = message };
}

/// <summary>
/// 适配器之上的手动调试。老化进行中、急停或安全回路断开时禁止运动和输出。
/// 回零或寻限位进行中只允许停止。未连接时操作失败，不自动开卡。
/// 门或光栅遮挡且检测启用时，点动、相对和绝对速度不超过该轴速度档 MaxVel 的最大值乘以
/// <see cref="MotionLimits.DoorOpenSpeedRatio"/>。
/// </summary>
public interface IDebugService
{
    /// <summary>手动回零进行中。关机拦截需要查询该状态（SPEC FR-14）。</summary>
    bool IsHoming { get; }

    /// <summary>寻限位进行中。关机拦截需要查询该状态（SPEC FR-14）。</summary>
    bool IsFindingTravel { get; }

    /// <summary>退出过程中禁止再开始回零或寻限位。</summary>
    void PreventOperationsOnExit()
    {
    }

    DebugGate GetGate();

    /// <summary>相对或绝对运动前查询。点动不查软行程。</summary>
    SoftTravelCheck CheckSoftTravel(string axisName, double targetPosition);

    Task<OperationResult> HomeAsync(string axisName, CancellationToken cancellationToken = default);

    Task<OperationResult> SetZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default);

    Task<OperationResult> ClearFaultAsync(string axisName, CancellationToken cancellationToken = default);

    Task<OperationResult> ClearAllFaultsAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> EnableAsync(string axisName, CancellationToken cancellationToken = default);

    Task<OperationResult> JogStartAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 松开点动。停不下来时再试 <see cref="MotionLimits.JogStopRetryCount"/> 次，仍然失败则全轴急停。
    /// </summary>
    Task<OperationResult> JogStopAsync(string axisName, CancellationToken cancellationToken = default);

    /// <summary>只下发，不等到位。</summary>
    Task<OperationResult> MoveRelativeAsync(
        string axisName,
        double distance,
        double velocity,
        CancellationToken cancellationToken = default);

    /// <summary>只下发，不等到位。</summary>
    Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        double velocity,
        CancellationToken cancellationToken = default);

    Task<OperationResult> StopAllMotorsAsync(CancellationToken cancellationToken = default);

    Task<OperationResult> CylinderExtendAsync(string cylinderName, CancellationToken cancellationToken = default);

    Task<OperationResult> CylinderRetractAsync(string cylinderName, CancellationToken cancellationToken = default);

    Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default);

    /// <summary>
    /// 写 DO。检测启用时，对应屏蔽输出只能关不能开。
    /// </summary>
    Task<OperationResult> WriteOutputAsync(string name, bool on, CancellationToken cancellationToken = default);

    /// <summary>
    /// 寻限位。安全轴不寻。需要已回零、板卡已连接、安全信号正常且轴静止。
    /// 成功后返回 Min/Max，并写入软行程文件。默认安全距离 2，最大寻找行程 1000。
    /// 若调用方已持有整批寻限位独占锁，则在该锁下执行，不再另占一把锁。
    /// </summary>
    Task<FindTravelResult> FindAxisTravelAsync(
        string axisName,
        double safetyDistance = DebugDefaults.FindTravelSafetyDistance,
        double maxTravel = DebugDefaults.FindTravelMaxDistance,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按速度档名绝对运动并等待到位。取消、停止或失败时停住该轴。
    /// 寻限位批次进行中时，仅批次持有者可以调用。
    /// </summary>
    Task<OperationResult> MoveAbsoluteAndWaitAsync(
        string axisName,
        double position,
        string speedName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 整批寻限位。占用与回零、复位、开始老化互斥的 FindingTravel 锁，直到安全轴移动、寻限位、回起点全部结束。
    /// 开始前检查安全信号、涉及轴已回零、全部轴静止。过程中每 50ms 复查安全信号。
    /// <paramref name="axisFound"/> 可能在非 UI 线程回调。
    /// </summary>
    Task<FindTravelBatchResult> RunFindTravelBatchAsync(
        FindTravelBatchRequest request,
        Action<FindTravelAxisResult>? axisFound = null,
        CancellationToken cancellationToken = default);
}

public sealed record FindTravelBatchRequest
{
    public IReadOnlyList<FindTravelBatchStep> Steps { get; init; } = [];

    public double SafetyDistance { get; init; } = DebugDefaults.FindTravelSafetyDistance;

    public double MaxTravel { get; init; } = DebugDefaults.FindTravelMaxDistance;
}

public sealed record FindTravelBatchStep
{
    public IReadOnlyList<FindTravelSafetyMove> SafetyAxes { get; init; } = [];

    public IReadOnlyList<FindTravelTarget> Targets { get; init; } = [];
}

public sealed record FindTravelSafetyMove
{
    public string AxisName { get; init; } = "";

    public double SafePos { get; init; }

    public string SpeedName { get; init; } = "";
}

public sealed record FindTravelTarget
{
    public string AxisName { get; init; } = "";

    public string SpeedName { get; init; } = "";
}

public sealed record FindTravelAxisResult
{
    public string AxisName { get; init; } = "";

    public double Start { get; init; }

    public double End { get; init; }
}

public sealed record FindTravelBatchResult
{
    public bool Success { get; init; }

    public bool Stopped { get; init; }

    public string Message { get; init; } = "";

    public IReadOnlyList<FindTravelAxisResult> Completed { get; init; } = [];

    public static FindTravelBatchResult Ok(IReadOnlyList<FindTravelAxisResult> completed, string message = "") =>
        new() { Success = true, Completed = completed, Message = message };

    public static FindTravelBatchResult Fail(
        string message,
        IReadOnlyList<FindTravelAxisResult>? completed = null,
        bool stopped = false) =>
        new()
        {
            Success = false,
            Stopped = stopped,
            Message = message,
            Completed = completed ?? [],
        };
}
