using System.Text.Json;
using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Shared.Contracts.Aging;

/// <summary>历史和报表共用的运行统计。属性名与现场日文件一致。</summary>
public sealed class AgingRunStats
{
    [JsonPropertyName("AxisCycles")]
    public long AxisCycles { get; set; }

    [JsonPropertyName("CylinderActions")]
    public long CylinderActions { get; set; }

    [JsonPropertyName("DoToggles")]
    public long DoToggles { get; set; }

    [JsonPropertyName("DiEvents")]
    public long DiEvents { get; set; }

    [JsonPropertyName("AlarmCount")]
    public long AlarmCount { get; set; }

    [JsonPropertyName("DiAssertFails")]
    public long DiAssertFails { get; set; }

    [JsonPropertyName("CycleCount")]
    public long CycleCount { get; set; }

    [JsonPropertyName("LastCycleSeconds")]
    public double LastCycleSeconds { get; set; }

    [JsonPropertyName("AvgCycleSeconds")]
    public double AvgCycleSeconds { get; set; }

    [JsonPropertyName("AccuracyChecks")]
    public long AccuracyChecks { get; set; }

    [JsonPropertyName("AccuracyFails")]
    public long AccuracyFails { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public AgingRunStats Copy() => new()
    {
        AxisCycles = AxisCycles,
        CylinderActions = CylinderActions,
        DoToggles = DoToggles,
        DiEvents = DiEvents,
        AlarmCount = AlarmCount,
        DiAssertFails = DiAssertFails,
        CycleCount = CycleCount,
        LastCycleSeconds = LastCycleSeconds,
        AvgCycleSeconds = AvgCycleSeconds,
        AccuracyChecks = AccuracyChecks,
        AccuracyFails = AccuracyFails,
        ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData),
    };
}

/// <summary>引擎当前看板。事件里传递的实例是快照，订阅方不要修改。这不是日文件记录。</summary>
public sealed class AgingRunData
{
    public string? RunId { get; set; }

    public AgingEngineState State { get; set; }

    public string Operator { get; set; } = "";

    public string LineStation { get; set; } = "";

    public RunMode RunMode { get; set; }

    public int CompletedCycles { get; set; }

    public int? PlannedCycles { get; set; }

    public double? PlannedDurationHours { get; set; }

    public TimeSpan Elapsed { get; set; }

    public TimeSpan? EstimatedRemaining { get; set; }

    /// <summary>0 到 1。</summary>
    public double Progress { get; set; }

    public AgingRunStats Stats { get; set; } = new();

    public string? Message { get; set; }

    public AgingRunData Copy() => new()
    {
        RunId = RunId,
        State = State,
        Operator = Operator,
        LineStation = LineStation,
        RunMode = RunMode,
        CompletedCycles = CompletedCycles,
        PlannedCycles = PlannedCycles,
        PlannedDurationHours = PlannedDurationHours,
        Elapsed = Elapsed,
        EstimatedRemaining = EstimatedRemaining,
        Progress = Progress,
        Stats = Stats.Copy(),
        Message = Message,
    };
}

/// <summary>
/// 日历史中的一条运行。日文件本身是这种记录的 JSON 数组。
/// 进行中快照的 <c>EndTime</c> 与 <c>FinalState</c> 为空。
/// <c>FinalState</c> 保存 <see cref="StoredFinalState"/> 文本，不用枚举。
/// </summary>
public sealed class AgingSessionRecord
{
    private List<SessionFaultLog> _faults = [];

    private List<RunEvent> _events = [];

    private List<AccuracyRecord> _accuracyRecords = [];

    private AgingRunStats _stats = new();

    [JsonPropertyName("Id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("RecipeId")]
    public string RecipeId { get; set; } = "";

    [JsonPropertyName("RecipeName")]
    public string RecipeName { get; set; } = "";

    [JsonPropertyName("MachineType")]
    public string MachineType { get; set; } = "";

    [JsonPropertyName("Operator")]
    public string Operator { get; set; } = "";

    [JsonPropertyName("StartTime")]
    public DateTimeOffset StartTime { get; set; }

    [JsonPropertyName("EndTime")]
    public DateTimeOffset? EndTime { get; set; }

    [JsonPropertyName("TotalCycles")]
    public int TotalCycles { get; set; }

    [JsonPropertyName("CompletedCycles")]
    public int CompletedCycles { get; set; }

    [JsonPropertyName("IsSuccess")]
    public bool IsSuccess { get; set; }

    [JsonPropertyName("FailureReason")]
    public string? FailureReason { get; set; }

    [JsonPropertyName("Faults")]
    public List<SessionFaultLog> Faults
    {
        get => _faults;
        set => _faults = value ?? [];
    }

    [JsonPropertyName("MachineId")]
    public string MachineId { get; set; } = "";

    [JsonPropertyName("MachineName")]
    public string MachineName { get; set; } = "";

    [JsonPropertyName("RunMode")]
    public RunMode RunMode { get; set; }

    [JsonPropertyName("DurationHours")]
    public double DurationHours { get; set; }

    [JsonPropertyName("FinalState")]
    public string? FinalState { get; set; }

    [JsonPropertyName("Stats")]
    public AgingRunStats Stats
    {
        get => _stats;
        set => _stats = value ?? new();
    }

    [JsonPropertyName("Events")]
    public List<RunEvent> Events
    {
        get => _events;
        set => _events = value ?? [];
    }

    [JsonPropertyName("AccuracyRecords")]
    public List<AccuracyRecord> AccuracyRecords
    {
        get => _accuracyRecords;
        set => _accuracyRecords = value ?? [];
    }

    [JsonPropertyName("AccuracyTolerance")]
    public double AccuracyTolerance { get; set; }

    [JsonPropertyName("DryRun")]
    public bool DryRun { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// 一次定位抽检。精度文件和会话里的 <c>AccuracyRecords</c> 都是这种记录的数组。
/// <c>AxisId</c> 是数字。<c>Target</c> 是 <c>End</c> 或 <c>Start</c> 文本，位置在 <c>TargetPos</c>。
/// </summary>
public sealed class AccuracyRecord
{
    [JsonPropertyName("Time")]
    public DateTime Time { get; set; }

    [JsonPropertyName("Cycle")]
    public int Cycle { get; set; }

    [JsonPropertyName("AxisId")]
    public int AxisId { get; set; }

    [JsonPropertyName("AxisName")]
    public string AxisName { get; set; } = "";

    [JsonPropertyName("AxisGroup")]
    public string AxisGroup { get; set; } = "";

    [JsonPropertyName("Target")]
    public string Target { get; set; } = "";

    [JsonPropertyName("TargetPos")]
    public double TargetPos { get; set; }

    [JsonPropertyName("ActualPos")]
    public double ActualPos { get; set; }

    [JsonPropertyName("Deviation")]
    public double Deviation { get; set; }

    [JsonPropertyName("Pass")]
    public bool Pass { get; set; }

    [JsonPropertyName("SpeedName")]
    public string SpeedName { get; set; } = "";

    [JsonPropertyName("SpeedValue")]
    public double SpeedValue { get; set; }

    [JsonPropertyName("AccTime")]
    public double AccTime { get; set; }

    [JsonPropertyName("DecTime")]
    public double DecTime { get; set; }

    [JsonPropertyName("LoadStatus")]
    public AxisLoadStatus LoadStatus { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>会话 <c>Faults</c> 数组里的一条。属性名与已有文件一致。</summary>
public sealed class SessionFaultLog
{
    [JsonPropertyName("Timestamp")]
    public DateTime Timestamp { get; set; }

    [JsonPropertyName("Code")]
    public string Code { get; set; } = "";

    [JsonPropertyName("Message")]
    public string Message { get; set; } = "";
}

/// <summary>
/// 会话 <c>Events</c> 数组里的一条，也是引擎运行日志的一行。
/// <c>Level</c> 按文件里的文本保存。界面保留最近 <see cref="AgingLimits.RunLogUiLimit"/> 行。
/// </summary>
public sealed class RunEvent
{
    [JsonPropertyName("Time")]
    public DateTime Time { get; set; }

    [JsonPropertyName("Level")]
    public string Level { get; set; } = "";

    [JsonPropertyName("Message")]
    public string Message { get; set; } = "";
}
