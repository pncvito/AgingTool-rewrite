using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgingTool.Shared.Contracts.Recipe;

/// <summary>
/// <c>Burnin/Config/BurnIn.json</c>。属性名、默认值和枚举数值与 SPEC §6.3 及现场文件一致。
/// 未知属性放在 <see cref="ExtensionData"/>，保存时原样写回。
/// </summary>
public sealed class BurnInConfig
{
    private List<BurnInTask> _tasks = [];

    private List<BurnInMutexGroup> _mutexGroups = [];

    private List<BurnInAxis>? _endStep;

    [JsonPropertyName("RepeatTimes")]
    public int RepeatTimes { get; set; } = BurnInDefaults.RepeatTimes;

    [JsonPropertyName("Tasks")]
    public List<BurnInTask> Tasks
    {
        get => _tasks;
        set => _tasks = value ?? [];
    }

    /// <summary>仅文件。每组含 <c>GroupName</c> 和完整轴条目 <c>Axes</c>。</summary>
    [JsonPropertyName("MutexGroups")]
    public List<BurnInMutexGroup> MutexGroups
    {
        get => _mutexGroups;
        set => _mutexGroups = value ?? [];
    }

    /// <summary>
    /// 仅文件。null 表示所有启用往复轴都做收尾；空数组表示不收尾。
    /// 元素与步骤轴相同。
    /// </summary>
    [JsonPropertyName("EndStep")]
    public List<BurnInAxis>? EndStep
    {
        get => _endStep;
        set => _endStep = value;
    }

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
    public bool EndsAllEnabledAxes => EndStep is null;

    [JsonIgnore]
    public bool SkipsFinishMove => EndStep is { Count: 0 };
}

/// <summary>互斥组。仅文件。<c>Axes</c> 是完整轴条目。</summary>
public sealed class BurnInMutexGroup
{
    private List<BurnInAxis> _axes = [];

    [JsonPropertyName("GroupName")]
    public string GroupName { get; set; } = "";

    [JsonPropertyName("Axes")]
    public List<BurnInAxis> Axes
    {
        get => _axes;
        set => _axes = value ?? [];
    }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>老化步骤。JSON 名与 SPEC §6.3 的 <c>BurnInTask</c> 字段一致。</summary>
public sealed class BurnInTask
{
    private List<BurnInAxis> _axes = [];

    private List<BurnInCylinder> _cylinders = [];

    private List<BurnInDiSignal> _diSignals = [];

    private List<BurnInDoSignal> _doSignals = [];

    private List<BurnInAxis> _safeAxes = [];

    [JsonPropertyName("TaskName")]
    public string TaskName { get; set; } = "";

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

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

    /// <summary>安全轴，字段与往复轴相同，含 <c>Enabled</c>。</summary>
    [JsonPropertyName("SafeAxes")]
    public List<BurnInAxis> SafeAxes
    {
        get => _safeAxes;
        set => _safeAxes = value ?? [];
    }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>步骤内的轴，也用于安全轴、互斥组成员和收尾轴。</summary>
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

/// <summary>步骤内气缸。名称为 <c>CylinderName</c>，<c>DelayMs</c> 为小数，默认 500。</summary>
public sealed class BurnInCylinder
{
    [JsonPropertyName("CylinderName")]
    public string CylinderName { get; set; } = "";

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("Remark")]
    public string Remark { get; set; } = "";

    [JsonPropertyName("DelayMs")]
    public double DelayMs { get; set; } = BurnInDefaults.DelayMs;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>步骤内 DO。名称为 <c>DoName</c>，<c>DelayMs</c> 为小数，默认 500。</summary>
public sealed class BurnInDoSignal
{
    [JsonPropertyName("DoName")]
    public string DoName { get; set; } = "";

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("Remark")]
    public string Remark { get; set; } = "";

    [JsonPropertyName("DelayMs")]
    public double DelayMs { get; set; } = BurnInDefaults.DelayMs;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// 步骤内 DI。名称为 <c>DiName</c>。
/// <c>SampleSeconds</c> 默认 4，小于等于 0 时引擎按 4 秒采样。
/// <c>ExpectedLevel</c> 默认 -1（不判断），0 为低，1 为高。
/// </summary>
public sealed class BurnInDiSignal
{
    [JsonPropertyName("DiName")]
    public string DiName { get; set; } = "";

    [JsonPropertyName("Enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("Remark")]
    public string Remark { get; set; } = "";

    [JsonPropertyName("SampleSeconds")]
    public double SampleSeconds { get; set; } = BurnInDefaults.SampleSeconds;

    [JsonPropertyName("MinToggleCount")]
    public int MinToggleCount { get; set; }

    [JsonPropertyName("ExpectedLevel")]
    public int ExpectedLevel { get; set; } = BurnInDefaults.ExpectedLevel;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
