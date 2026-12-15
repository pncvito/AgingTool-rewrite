using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AgingTool.Shared.Contracts.Recipe;

/// <summary>
/// <c>Burnin/Config/BurnIn.json</c>。属性名、默认值和 <see cref="RunMode"/> 数值与 SPEC §6.3 一致。
/// 未知属性放在 <see cref="ExtensionData"/>，保存时原样写回。
/// </summary>
public sealed class BurnInConfig
{
    [JsonPropertyName("RepeatTimes")]
    public int RepeatTimes { get; set; } = BurnInDefaults.RepeatTimes;

    private List<BurnInTask> _tasks = [];

    private JsonArray _mutexGroups = new();

    [JsonPropertyName("Tasks")]
    public List<BurnInTask> Tasks
    {
        get => _tasks;
        set => _tasks = value ?? [];
    }

    /// <summary>仅文件。元素结构 SPEC 未展开，按原始 JSON 保留。</summary>
    [JsonPropertyName("MutexGroups")]
    public JsonArray MutexGroups
    {
        get => _mutexGroups;
        set => _mutexGroups = value ?? new JsonArray();
    }

    /// <summary>
    /// 仅文件。null 表示所有启用往复轴都做收尾；空数组表示不收尾。
    /// </summary>
    [JsonPropertyName("EndStep")]
    public JsonNode? EndStep { get; set; }

    [JsonPropertyName("RunMode")]
    public RunMode RunMode { get; set; } = RunMode.Cycle;

    [JsonPropertyName("DurationHours")]
    public double DurationHours { get; set; } = BurnInDefaults.DurationHours;

    /// <summary>仅文件。</summary>
    [JsonPropertyName("DryRun")]
    public bool DryRun { get; set; }

    /// <summary>仅文件。小于等于 0 表示不限制连续失败次数。</summary>
    [JsonPropertyName("MaxConsecutiveFailures")]
    public int MaxConsecutiveFailures { get; set; } = BurnInDefaults.MaxConsecutiveFailures;

    /// <summary>仅文件。</summary>
    [JsonPropertyName("StopOnDiAssertFail")]
    public bool StopOnDiAssertFail { get; set; } = true;

    /// <summary>仅文件。</summary>
    [JsonPropertyName("StopOnAxisAlarm")]
    public bool StopOnAxisAlarm { get; set; } = true;

    /// <summary>小于等于 0 不抽检。</summary>
    [JsonPropertyName("AccuracyTolerance")]
    public double AccuracyTolerance { get; set; } = BurnInDefaults.AccuracyTolerance;

    /// <summary>每 N 轮抽检一次。</summary>
    [JsonPropertyName("AccuracySampleInterval")]
    public int AccuracySampleInterval { get; set; } = BurnInDefaults.AccuracySampleInterval;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    [JsonIgnore]
    public bool EndsAllEnabledAxes =>
        EndStep is null || EndStep.GetValueKind() is JsonValueKind.Null or JsonValueKind.Undefined;

    [JsonIgnore]
    public bool SkipsFinishMove => EndStep is JsonArray { Count: 0 };
}

/// <summary>老化步骤。JSON 名与 SPEC §6.3 的 <c>BurnInTask</c> 字段一致。</summary>
public sealed class BurnInTask
{
    [JsonPropertyName("TaskName")]
    public string TaskName { get; set; } = "";

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    private List<BurnInAxis> _axes = [];

    private List<BurnInCylinder> _cylinders = [];

    private List<BurnInDiSignal> _diSignals = [];

    private List<BurnInDoSignal> _doSignals = [];

    private List<BurnInSafeAxis> _safeAxes = [];

    [JsonPropertyName("Axes")]
    public List<BurnInAxis> Axes
    {
        get => _axes;
        set => _axes = value ?? [];
    }

    [JsonPropertyName("Cylinders")]
    public List<BurnInCylinder> Cylinders
    {
        get => _cylinders;
        set => _cylinders = value ?? [];
    }

    [JsonPropertyName("DiSignals")]
    public List<BurnInDiSignal> DiSignals
    {
        get => _diSignals;
        set => _diSignals = value ?? [];
    }

    [JsonPropertyName("DoSignals")]
    public List<BurnInDoSignal> DoSignals
    {
        get => _doSignals;
        set => _doSignals = value ?? [];
    }

    [JsonPropertyName("SafeAxes")]
    public List<BurnInSafeAxis> SafeAxes
    {
        get => _safeAxes;
        set => _safeAxes = value ?? [];
    }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>步骤内的往复轴。</summary>
public sealed class BurnInAxis
{
    [JsonPropertyName("AxisGroup")]
    public string AxisGroup { get; set; } = "";

    [JsonPropertyName("AxisIndex")]
    public int AxisIndex { get; set; }

    [JsonPropertyName("AxisName")]
    public string AxisName { get; set; } = "";

    [JsonPropertyName("StartPos")]
    public double StartPos { get; set; }

    [JsonPropertyName("EndPos")]
    public double EndPos { get; set; }

    [JsonPropertyName("SafePos")]
    public double SafePos { get; set; }

    [JsonPropertyName("SpeedName")]
    public string SpeedName { get; set; } = BurnInDefaults.SpeedName;

    /// <summary>仅文件。</summary>
    [JsonPropertyName("MutexGroup")]
    public string MutexGroup { get; set; } = "";

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("Remark")]
    public string Remark { get; set; } = "";

    [JsonPropertyName("LoadStatus")]
    public AxisLoadStatus LoadStatus { get; set; } = AxisLoadStatus.NoLoad;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>步骤开始时先走到安全位的轴。</summary>
public sealed class BurnInSafeAxis
{
    [JsonPropertyName("AxisGroup")]
    public string AxisGroup { get; set; } = "";

    [JsonPropertyName("AxisIndex")]
    public int AxisIndex { get; set; }

    [JsonPropertyName("AxisName")]
    public string AxisName { get; set; } = "";

    [JsonPropertyName("SafePos")]
    public double SafePos { get; set; }

    [JsonPropertyName("SpeedName")]
    public string SpeedName { get; set; } = BurnInDefaults.SpeedName;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>步骤内气缸。<c>DelayMs</c> 默认 500。名称对应硬件气缸，SPEC 未再展开其余字段。</summary>
public sealed class BurnInCylinder
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("DelayMs")]
    public int DelayMs { get; set; } = BurnInDefaults.DelayMs;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>步骤内 DO。<c>DelayMs</c> 默认 500。<c>Value</c> 为该步目标电平，true 表示打开。</summary>
public sealed class BurnInDoSignal
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("Value")]
    public bool Value { get; set; } = true;

    [JsonPropertyName("DelayMs")]
    public int DelayMs { get; set; } = BurnInDefaults.DelayMs;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// 步骤内 DI。<c>SampleSeconds</c> 默认 4，小于等于 0 时引擎按 4 秒采样。
/// <c>ExpectedLevel</c> 取 -1（不判断电平）、0（低）或 1（高）。
/// </summary>
public sealed class BurnInDiSignal
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("SampleSeconds")]
    public double SampleSeconds { get; set; } = BurnInDefaults.SampleSeconds;

    [JsonPropertyName("MinToggleCount")]
    public int MinToggleCount { get; set; }

    [JsonPropertyName("ExpectedLevel")]
    public int ExpectedLevel { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
