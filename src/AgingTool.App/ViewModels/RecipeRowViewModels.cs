using System.Text.Json;
using AgingTool.Shared.Contracts.Recipe;
using Prism.Mvvm;

namespace AgingTool.App.ViewModels;

/// <summary>Shared change notification for recipe editor rows.</summary>
public abstract class RecipeRowViewModel : BindableBase
{
    private readonly Action _changed;

    protected RecipeRowViewModel(Action changed)
    {
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
    }

    protected void NotifyEdited() => _changed();

    protected bool SetEdited<T>(ref T storage, T value, string propertyName)
    {
        if (!SetProperty(ref storage, value, propertyName))
        {
            return false;
        }

        NotifyEdited();
        return true;
    }
}

/// <summary>往复轴或安全轴行。界面不显示 <see cref="MutexGroup"/>，保存时原样写回。</summary>
public sealed class RecipeAxisRowViewModel : RecipeRowViewModel
{
    private string _axisGroup = "";
    private int _axisIndex;
    private string _axisName = "";
    private double _startPos;
    private double _endPos;
    private double _safePos;
    private string _speedName = BurnInDefaults.SpeedName;
    private bool _enabled = true;
    private string _remark = "";
    private AxisLoadStatus _loadStatus = AxisLoadStatus.NoLoad;

    public RecipeAxisRowViewModel(Action changed, bool isSafeAxis)
        : base(changed)
    {
        IsSafeAxis = isSafeAxis;
    }

    public bool IsSafeAxis { get; }

    public string MutexGroup { get; set; } = "";

    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public string AxisGroup
    {
        get => _axisGroup;
        set => SetEdited(ref _axisGroup, value ?? "", nameof(AxisGroup));
    }

    public int AxisIndex
    {
        get => _axisIndex;
        set => SetEdited(ref _axisIndex, value, nameof(AxisIndex));
    }

    public string AxisName
    {
        get => _axisName;
        set => SetEdited(ref _axisName, value ?? "", nameof(AxisName));
    }

    public double StartPos
    {
        get => _startPos;
        set => SetEdited(ref _startPos, value, nameof(StartPos));
    }

    public double EndPos
    {
        get => _endPos;
        set => SetEdited(ref _endPos, value, nameof(EndPos));
    }

    public double SafePos
    {
        get => _safePos;
        set => SetEdited(ref _safePos, value, nameof(SafePos));
    }

    public string SpeedName
    {
        get => _speedName;
        set => SetEdited(ref _speedName, value ?? "", nameof(SpeedName));
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetEdited(ref _enabled, value, nameof(Enabled));
    }

    public string Remark
    {
        get => _remark;
        set => SetEdited(ref _remark, value ?? "", nameof(Remark));
    }

    public AxisLoadStatus LoadStatus
    {
        get => _loadStatus;
        set => SetEdited(ref _loadStatus, value, nameof(LoadStatus));
    }

    public static RecipeAxisRowViewModel FromAxis(BurnInAxis axis, Action changed, bool isSafeAxis)
    {
        ArgumentNullException.ThrowIfNull(axis);
        var row = new RecipeAxisRowViewModel(changed, isSafeAxis)
        {
            MutexGroup = axis.MutexGroup ?? "",
            ExtensionData = CloneExtension(axis.ExtensionData),
        };
        row.LoadSilent(axis);
        return row;
    }

    public BurnInAxis ToAxis() =>
        new()
        {
            AxisGroup = AxisGroup,
            AxisIndex = AxisIndex,
            AxisName = AxisName,
            StartPos = StartPos,
            EndPos = EndPos,
            SafePos = SafePos,
            SpeedName = SpeedName,
            MutexGroup = MutexGroup,
            Enabled = Enabled,
            Remark = Remark,
            LoadStatus = LoadStatus,
            ExtensionData = CloneExtension(ExtensionData),
        };

    public void ApplyTravel(double start, double end)
    {
        StartPos = Math.Round(start, 3);
        EndPos = Math.Round(end, 3);
    }

    private void LoadSilent(BurnInAxis axis)
    {
        _axisGroup = axis.AxisGroup ?? "";
        _axisIndex = axis.AxisIndex;
        _axisName = axis.AxisName ?? "";
        _startPos = axis.StartPos;
        _endPos = axis.EndPos;
        _safePos = axis.SafePos;
        _speedName = axis.SpeedName ?? "";
        _enabled = axis.Enabled;
        _remark = axis.Remark ?? "";
        _loadStatus = axis.LoadStatus;
    }

    internal static Dictionary<string, JsonElement>? CloneExtension(Dictionary<string, JsonElement>? source) =>
        source is null ? null : new Dictionary<string, JsonElement>(source);
}

public sealed class RecipeCylinderRowViewModel : RecipeRowViewModel
{
    private string _cylinderName = "";
    private bool _enabled = true;
    private string _remark = "";
    private double _delayMs = BurnInDefaults.DelayMs;

    public RecipeCylinderRowViewModel(Action changed)
        : base(changed)
    {
    }

    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public string CylinderName
    {
        get => _cylinderName;
        set => SetEdited(ref _cylinderName, value ?? "", nameof(CylinderName));
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetEdited(ref _enabled, value, nameof(Enabled));
    }

    public string Remark
    {
        get => _remark;
        set => SetEdited(ref _remark, value ?? "", nameof(Remark));
    }

    public double DelayMs
    {
        get => _delayMs;
        set => SetEdited(ref _delayMs, value, nameof(DelayMs));
    }

    public static RecipeCylinderRowViewModel FromCylinder(BurnInCylinder cylinder, Action changed)
    {
        ArgumentNullException.ThrowIfNull(cylinder);
        var row = new RecipeCylinderRowViewModel(changed)
        {
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(cylinder.ExtensionData),
        };
        row._cylinderName = cylinder.CylinderName ?? "";
        row._enabled = cylinder.Enabled;
        row._remark = cylinder.Remark ?? "";
        row._delayMs = cylinder.DelayMs;
        return row;
    }

    public BurnInCylinder ToCylinder() =>
        new()
        {
            CylinderName = CylinderName,
            Enabled = Enabled,
            Remark = Remark,
            DelayMs = DelayMs,
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(ExtensionData),
        };
}

public sealed class RecipeDoRowViewModel : RecipeRowViewModel
{
    private string _doName = "";
    private bool _enabled = true;
    private string _remark = "";
    private double _delayMs = BurnInDefaults.DelayMs;

    public RecipeDoRowViewModel(Action changed)
        : base(changed)
    {
    }

    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public string DoName
    {
        get => _doName;
        set => SetEdited(ref _doName, value ?? "", nameof(DoName));
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetEdited(ref _enabled, value, nameof(Enabled));
    }

    public string Remark
    {
        get => _remark;
        set => SetEdited(ref _remark, value ?? "", nameof(Remark));
    }

    public double DelayMs
    {
        get => _delayMs;
        set => SetEdited(ref _delayMs, value, nameof(DelayMs));
    }

    public static RecipeDoRowViewModel FromSignal(BurnInDoSignal signal, Action changed)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var row = new RecipeDoRowViewModel(changed)
        {
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(signal.ExtensionData),
        };
        row._doName = signal.DoName ?? "";
        row._enabled = signal.Enabled;
        row._remark = signal.Remark ?? "";
        row._delayMs = signal.DelayMs;
        return row;
    }

    public BurnInDoSignal ToSignal() =>
        new()
        {
            DoName = DoName,
            Enabled = Enabled,
            Remark = Remark,
            DelayMs = DelayMs,
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(ExtensionData),
        };
}

public sealed class RecipeDiRowViewModel : RecipeRowViewModel
{
    private string _diName = "";
    private bool _enabled = true;
    private string _remark = "";
    private double _sampleSeconds = BurnInDefaults.SampleSeconds;
    private int _minToggleCount;
    private int _expectedLevel = BurnInDefaults.ExpectedLevel;

    public RecipeDiRowViewModel(Action changed)
        : base(changed)
    {
    }

    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public string DiName
    {
        get => _diName;
        set => SetEdited(ref _diName, value ?? "", nameof(DiName));
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetEdited(ref _enabled, value, nameof(Enabled));
    }

    public string Remark
    {
        get => _remark;
        set => SetEdited(ref _remark, value ?? "", nameof(Remark));
    }

    public double SampleSeconds
    {
        get => _sampleSeconds;
        set => SetEdited(ref _sampleSeconds, value, nameof(SampleSeconds));
    }

    public int MinToggleCount
    {
        get => _minToggleCount;
        set => SetEdited(ref _minToggleCount, value, nameof(MinToggleCount));
    }

    public int ExpectedLevel
    {
        get => _expectedLevel;
        set => SetEdited(ref _expectedLevel, value, nameof(ExpectedLevel));
    }

    public static RecipeDiRowViewModel FromSignal(BurnInDiSignal signal, Action changed)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var row = new RecipeDiRowViewModel(changed)
        {
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(signal.ExtensionData),
        };
        row._diName = signal.DiName ?? "";
        row._enabled = signal.Enabled;
        row._remark = signal.Remark ?? "";
        row._sampleSeconds = signal.SampleSeconds;
        row._minToggleCount = signal.MinToggleCount;
        row._expectedLevel = signal.ExpectedLevel;
        return row;
    }

    public BurnInDiSignal ToSignal() =>
        new()
        {
            DiName = DiName,
            Enabled = Enabled,
            Remark = Remark,
            SampleSeconds = SampleSeconds,
            MinToggleCount = MinToggleCount,
            ExpectedLevel = ExpectedLevel,
            ExtensionData = RecipeAxisRowViewModel.CloneExtension(ExtensionData),
        };
}
