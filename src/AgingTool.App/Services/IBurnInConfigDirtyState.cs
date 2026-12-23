namespace AgingTool.App.Services;

/// <summary>
/// Shared unsaved-edit flag for the aging recipe. T21 sets <see cref="IsDirty"/>
/// when the recipe page has edits that are not on disk. RunMonitor reads it
/// before <c>IAgingEngine.StartAsync</c> (AC-09.1).
/// </summary>
public interface IBurnInConfigDirtyState
{
    bool IsDirty { get; }

    event Action? Changed;

    void SetDirty(bool isDirty);
}
