namespace AgingTool.App.Services;

/// <summary>Queries whether aging or other long machine operations are in progress (SPEC FR-14).</summary>
public interface IMachineBusyProbe
{
    bool IsAgingInProgress { get; }

    bool IsBoardResetting { get; }

    bool IsHoming { get; }

    bool IsFindingTravel { get; }
}
