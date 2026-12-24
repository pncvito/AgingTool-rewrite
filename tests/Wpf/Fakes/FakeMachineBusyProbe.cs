using AgingTool.App.Services;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeMachineBusyProbe : IMachineBusyProbe
{
    private readonly FakeAgingEngine _engine;
    private readonly FakeMotionAdapter? _motion;

    public FakeMachineBusyProbe(FakeAgingEngine engine, FakeMotionAdapter? motion = null)
    {
        _engine = engine;
        _motion = motion;
    }

    public bool BoardResetting { get; set; }

    public bool DebugHoming { get; set; }

    public bool FindingTravel { get; set; }

    public bool IsAgingInProgress =>
        _engine.State is AgingTool.Shared.Contracts.Aging.AgingEngineState.Prechecking
            or AgingTool.Shared.Contracts.Aging.AgingEngineState.Running
            or AgingTool.Shared.Contracts.Aging.AgingEngineState.Paused
            or AgingTool.Shared.Contracts.Aging.AgingEngineState.Stopping;

    public bool IsBoardResetting =>
        BoardResetting || _motion?.ConnectionState == MotionConnectionState.Resetting;

    public bool IsHoming => _engine.IsHoming || DebugHoming;

    public bool IsFindingTravel => FindingTravel;
}
