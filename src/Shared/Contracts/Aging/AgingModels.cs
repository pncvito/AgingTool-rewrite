using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts.Recipe;

namespace AgingTool.Shared.Contracts.Aging;

/// <summary>看板统计：轴循环、气缸、DO、DI、报警、定位超差。</summary>
public sealed class AgingRunStats
{
    [JsonPropertyName("AxisCycles")]
    public long AxisCycles { get; set; }

    [JsonPropertyName("CylinderCycles")]
    public long CylinderCycles { get; set; }

    [JsonPropertyName("DoCycles")]
    public long DoCycles { get; set; }

    [JsonPropertyName("DiCycles")]
    public long DiCycles { get; set; }

    [JsonPropertyName("AlarmCount")]
    public long AlarmCount { get; set; }

    [JsonPropertyName("AccuracyOutOfTolerance")]
    public long AccuracyOutOfTolerance { get; set; }

    public AgingRunStats Copy() => new()
    {
        AxisCycles = AxisCycles,
        CylinderCycles = CylinderCycles,
        DoCycles = DoCycles,
        DiCycles = DiCycles,
        AlarmCount = AlarmCount,
        AccuracyOutOfTolerance = AccuracyOutOfTolerance,
    };
}

/// <summary>引擎当前看板。事件里传递的实例是快照，订阅方不要修改。</summary>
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
/// 日历史中的一条运行。进行中快照的 <c>EndTime</c> 与 <c>FinalState</c> 为空。
/// 写入开始日那天的日文件，按 <c>RunId</c> 更新。
/// </summary>
public sealed class AgingSessionRecord
{
    [JsonPropertyName("RunId")]
    public string RunId { get; set; } = "";

    [JsonPropertyName("Operator")]
    public string Operator { get; set; } = "";

    [JsonPropertyName("LineStation")]
    public string LineStation { get; set; } = "";

    [JsonPropertyName("StartTime")]
    public DateTimeOffset StartTime { get; set; }

    [JsonPropertyName("EndTime")]
    public DateTimeOffset? EndTime { get; set; }

    [JsonPropertyName("FinalState")]
    public AgingFinalState? FinalState { get; set; }

    [JsonPropertyName("FailureReason")]
    public string? FailureReason { get; set; }

    [JsonPropertyName("RunMode")]
    public RunMode RunMode { get; set; }

    [JsonPropertyName("RepeatTimes")]
    public int RepeatTimes { get; set; }

    [JsonPropertyName("DurationHours")]
    public double DurationHours { get; set; }

    [JsonPropertyName("CompletedCycles")]
    public int CompletedCycles { get; set; }

    [JsonPropertyName("Stats")]
    public AgingRunStats Stats { get; set; } = new();
}

/// <summary>一天的历史文件。</summary>
public sealed class HistoryDayDocument
{
    private List<AgingSessionRecord> _sessions = [];

    [JsonPropertyName("Sessions")]
    public List<AgingSessionRecord> Sessions
    {
        get => _sessions;
        set => _sessions = value ?? [];
    }
}

/// <summary>一次定位抽检。超差只记录，不停机。</summary>
public sealed class AccuracyRecord
{
    [JsonPropertyName("Time")]
    public DateTimeOffset Time { get; set; }

    [JsonPropertyName("AxisName")]
    public string AxisName { get; set; } = "";

    [JsonPropertyName("Target")]
    public double Target { get; set; }

    [JsonPropertyName("Actual")]
    public double Actual { get; set; }

    [JsonPropertyName("Error")]
    public double Error { get; set; }

    [JsonPropertyName("OutOfTolerance")]
    public bool OutOfTolerance { get; set; }
}

/// <summary><c>Data/History/Accuracy/{RunId}.json</c>。</summary>
public sealed class AccuracyDocument
{
    [JsonPropertyName("RunId")]
    public string RunId { get; set; } = "";

    private List<AccuracyRecord> _records = [];

    [JsonPropertyName("Records")]
    public List<AccuracyRecord> Records
    {
        get => _records;
        set => _records = value ?? [];
    }
}

public enum RunEventKind
{
    Information = 0,
    Precheck = 1,
    State = 2,
    Motion = 3,
    Accuracy = 4,
    Fault = 5,
}

/// <summary>运行日志的一行。界面保留最近 <see cref="AgingLimits.RunLogUiLimit"/> 行。</summary>
public sealed record RunEvent(DateTimeOffset Time, RunEventKind Kind, AgingEngineState State, string Message);
