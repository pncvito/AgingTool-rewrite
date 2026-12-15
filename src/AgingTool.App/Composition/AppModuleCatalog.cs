using AgingTool.Modules.Aging;
using AgingTool.Modules.Alarm;
using AgingTool.Modules.Audit;
using AgingTool.Modules.Auth;
using AgingTool.Modules.Debug;
using AgingTool.Modules.History;
using AgingTool.Modules.Motion;
using AgingTool.Modules.Recipe;
using AgingTool.Modules.Report;

namespace AgingTool.App;

/// <summary>
/// Fixed code-catalog order. Modules register background services in OnInitialized,
/// so this is also the orchestrator start order: audit queue, history recorder, safety monitor.
/// </summary>
public static class AppModuleCatalog
{
    public static IReadOnlyList<Type> ModuleTypes { get; } =
    [
        typeof(MotionModule),
        typeof(RecipeModule),
        typeof(AlarmModule),
        typeof(AuthModule),
        typeof(AuditModule),
        typeof(HistoryModule),
        typeof(ReportModule),
        typeof(AgingModule),
        typeof(DebugModule),
    ];
}
