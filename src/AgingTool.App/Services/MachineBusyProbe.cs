using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.App.Services;

/// <summary>Production busy probe over the aging engine, motion adapter, and debug service.</summary>
public sealed class MachineBusyProbe : IMachineBusyProbe
{
    private readonly IAgingEngine _engine;
    private readonly IMotionAdapter _motion;
    private readonly IDebugService _debug;
    private readonly IBoardOperationGate? _board;
    private readonly HardwareConnectionService? _hardware;

    public MachineBusyProbe(
        IAgingEngine engine,
        IMotionAdapter motion,
        IDebugService debug,
        IBoardOperationGate? board = null,
        HardwareConnectionService? hardware = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _motion = motion ?? throw new ArgumentNullException(nameof(motion));
        _debug = debug ?? throw new ArgumentNullException(nameof(debug));
        _board = board;
        _hardware = hardware;
    }

    public bool IsAgingInProgress => IsAgingActive(_engine.State);

    public bool IsBoardResetting =>
        _hardware?.State == MotionConnectionState.Resetting
        || _board?.Current == BoardOperation.Resetting
        || _motion.ConnectionState == MotionConnectionState.Resetting;

    public bool IsHoming => _engine.IsHoming || _debug.IsHoming;

    public bool IsFindingTravel => _debug.IsFindingTravel;

    internal static bool IsAgingActive(AgingEngineState state) =>
        state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping;
}
