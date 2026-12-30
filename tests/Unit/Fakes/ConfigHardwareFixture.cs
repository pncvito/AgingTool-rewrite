using System.Text.Json;
using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Fakes;

/// <summary>
/// 仓库根目录。测试输出目录在 bin 下，向上查找 <c>AgingTool.slnx</c>。
/// </summary>
public static class TestPaths
{
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AgingTool.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("找不到 AgingTool.slnx。");
    }
}

/// <summary>
/// SPEC §6.2 点名的 <c>ConfigHardware_EpIQC_1045</c> 夹具。
/// 原参考仓库里的那份文件不在本仓库，这里是按相同文件名做的小型占位数据：
/// 机台 1045-001、EPIQC、McBAC632E、门和光栅检测关闭。
/// 轴、速度和 IO 的字段布局只给测试替身用，不是 T14 的生产解析器。
/// </summary>
public static class ConfigHardwareFixture
{
    public const string FolderName = "ConfigHardware_EpIQC_1045";

    public const string MotionCardFileName = "MC.json";
    public const string AxisFileName = "Axis.Json";
    public const string SpeedFileName = "Speed.json";
    public const string DigitalInputFileName = "DI.json";
    public const string DigitalOutputFileName = "DO.json";
    public const string CylinderFileName = "Cylinder.Json";
    public const string AxisGroupFileName = "AxisGroup.Json";
    public const string MachineSettingFileName = "MachineSetting.Json";
    public const string MachineTypeFileName = "MachineType.json";
    public const string EmcEquivFileName = "脉冲当量配置.ini";

    private static readonly JsonSerializerOptions Json = CreateJson();

    public static string Location
    {
        get
        {
            var source = Path.Combine(TestPaths.RepoRoot(), "tests", "Unit", "Fixtures", FolderName);
            if (File.Exists(Path.Combine(source, MotionCardFileName)))
            {
                return source;
            }

            var copied = Path.Combine(AppContext.BaseDirectory, "Fixtures", FolderName);
            if (File.Exists(Path.Combine(copied, MotionCardFileName)))
            {
                return copied;
            }

            throw new DirectoryNotFoundException($"找不到硬件夹具 {FolderName}。");
        }
    }

    public static MotionConfigProjection ReadProjection() => ReadProjection(Location);

    public static MotionConfigProjection ReadProjection(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var card = ReadRequired<CardFile>(directory, MotionCardFileName);
        var axes = ReadRequired<AxisFile>(directory, AxisFileName);
        var speeds = ReadRequired<SpeedFile>(directory, SpeedFileName);
        var inputs = ReadOptional<IoFile>(directory, DigitalInputFileName);
        var outputs = ReadOptional<IoFile>(directory, DigitalOutputFileName);
        var cylinders = ReadOptional<CylinderFile>(directory, CylinderFileName);
        var groups = ReadOptional<GroupFile>(directory, AxisGroupFileName);
        var machine = ReadOptional<SettingFile>(directory, MachineSettingFileName);
        var machineType = ReadOptional<TypeFile>(directory, MachineTypeFileName);

        return new MotionConfigProjection
        {
            AutoOpen = card.AutoOpen,
            Machine = new MachineInfo
            {
                MachineId = machine?.MachineId ?? "",
                Name = machine?.MachineName ?? "",
                Model = machineType?.MachineType ?? "",
                ControllerType = card.Type ?? "",
            },
            IsDoorEnable = machine?.IsDoorEnable ?? false,
            IsGratingEnable = machine?.IsGratingEnable ?? false,
            HasMachineSetting = machine is not null,
            Axes = ToAxes(axes),
            Speeds = ToSpeeds(speeds),
            DigitalInputs = ToInputs(inputs),
            DigitalOutputs = ToOutputs(outputs),
            Cylinders = ToCylinders(cylinders),
            AxisGroups = ToGroups(groups),
        };
    }

    private static IReadOnlyList<AxisInfo> ToAxes(AxisFile file)
    {
        var axes = new List<AxisInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in file.Axes ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Name))
            {
                throw new InvalidDataException($"{AxisFileName} 有缺少名称的轴。");
            }

            if (row.HomeKind is null)
            {
                throw new InvalidDataException($"{AxisFileName} 的 {row.Name} 缺少 HomeKind。");
            }

            if (!names.Add(row.Name))
            {
                throw new InvalidDataException($"{AxisFileName} 的轴名重复：{row.Name}");
            }

            axes.Add(new AxisInfo
            {
                Name = row.Name,
                Channel = row.Channel,
                HomeKind = row.HomeKind.Value,
                HomeOrder = row.HomeOrder,
                HomeDirection = row.HomeDirection,
                HomeSpeedName = string.IsNullOrWhiteSpace(row.HomeSpeedName) ? "Move" : row.HomeSpeedName,
                HomePosition = row.HomePosition,
                IsAbsEncoder = row.IsAbsEncoder || row.HomeKind.Value == AxisHomeKind.AbsoluteEncoder,
                IsHasEncoder = row.IsHasEncoder,
            });
        }

        if (axes.Count == 0)
        {
            throw new InvalidDataException($"{AxisFileName} 没有轴。");
        }

        return axes;
    }

    private static IReadOnlyList<SpeedProfile> ToSpeeds(SpeedFile file)
    {
        var speeds = new List<SpeedProfile>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in file.Speeds ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Name))
            {
                throw new InvalidDataException($"{SpeedFileName} 有缺少名称的速度档。");
            }

            if (!names.Add(row.Name))
            {
                throw new InvalidDataException($"{SpeedFileName} 的速度档重复：{row.Name}");
            }

            speeds.Add(new SpeedProfile
            {
                Name = row.Name,
                MoveVel = row.MoveVel,
                MaxVel = row.MaxVel,
            });
        }

        if (speeds.Count == 0)
        {
            throw new InvalidDataException($"{SpeedFileName} 没有速度档。");
        }

        return speeds;
    }

    private static IReadOnlyList<DiInfo> ToInputs(IoFile? file)
    {
        var inputs = new List<DiInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in file?.Inputs ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Name) || !names.Add(row.Name))
            {
                throw new InvalidDataException($"{DigitalInputFileName} 的输入名无效或重复。");
            }

            inputs.Add(new DiInfo
            {
                Name = row.Name,
                Channel = row.Channel,
                Func = row.Func,
                ValueNegation = row.ValueNegation,
            });
        }

        return inputs;
    }

    private static IReadOnlyList<DoInfo> ToOutputs(IoFile? file)
    {
        var outputs = new List<DoInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in file?.Outputs ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Name) || !names.Add(row.Name))
            {
                throw new InvalidDataException($"{DigitalOutputFileName} 的输出名无效或重复。");
            }

            outputs.Add(new DoInfo
            {
                Name = row.Name,
                Channel = row.Channel,
                ValueNegation = row.ValueNegation,
            });
        }

        return outputs;
    }

    private static IReadOnlyList<CylinderInfo> ToCylinders(CylinderFile? file)
    {
        var cylinders = new List<CylinderInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in file?.Cylinders ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Name) || !names.Add(row.Name))
            {
                throw new InvalidDataException($"{CylinderFileName} 的气缸名无效或重复。");
            }

            cylinders.Add(new CylinderInfo
            {
                Name = row.Name,
                ExtendOutput = row.ExtendOutput,
                RetractOutput = row.RetractOutput,
                ExtendInput = row.ExtendInput,
                RetractInput = row.RetractInput,
            });
        }

        return cylinders;
    }

    private static IReadOnlyList<AxisGroupInfo> ToGroups(GroupFile? file)
    {
        var groups = new List<AxisGroupInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in file?.Groups ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Name) || !names.Add(row.Name))
            {
                throw new InvalidDataException($"{AxisGroupFileName} 的轴组名无效或重复。");
            }

            groups.Add(new AxisGroupInfo
            {
                Name = row.Name,
                Axes = row.Axes ?? [],
            });
        }

        return groups;
    }

    private static T ReadRequired<T>(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"夹具缺少 {fileName}。");
        }

        return Read<T>(path, fileName);
    }

    private static T? ReadOptional<T>(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
        {
            return default;
        }

        return Read<T>(path, fileName);
    }

    private static T Read<T>(string path, string fileName)
    {
        try
        {
            var model = JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
            if (model is null)
            {
                throw new InvalidDataException($"{fileName} 是空的。");
            }

            return model;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{fileName} 无法解析：{ex.Message}", ex);
        }
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed class CardFile
    {
        [JsonPropertyName("$type")]
        public string? Type { get; set; }

        public bool AutoOpen { get; set; } = true;
    }

    private sealed class SettingFile
    {
        public string? MachineId { get; set; }

        public string? MachineName { get; set; }

        public bool IsDoorEnable { get; set; }

        public bool IsGratingEnable { get; set; }
    }

    private sealed class TypeFile
    {
        public string? MachineType { get; set; }
    }

    private sealed class AxisFile
    {
        public List<AxisRow>? Axes { get; set; }
    }

    private sealed class AxisRow
    {
        public string? Name { get; set; }

        public int Channel { get; set; }

        public AxisHomeKind? HomeKind { get; set; }

        public int HomeOrder { get; set; }

        public int HomeDirection { get; set; }

        public string? HomeSpeedName { get; set; }

        public double HomePosition { get; set; }

        public bool IsAbsEncoder { get; set; }

        public bool IsHasEncoder { get; set; }
    }

    private sealed class SpeedFile
    {
        public List<SpeedRow>? Speeds { get; set; }
    }

    private sealed class SpeedRow
    {
        public string? Name { get; set; }

        public double MoveVel { get; set; }

        public double MaxVel { get; set; }
    }

    private sealed class IoFile
    {
        public List<IoRow>? Inputs { get; set; }

        public List<IoRow>? Outputs { get; set; }
    }

    private sealed class IoRow
    {
        public string? Name { get; set; }

        public int Channel { get; set; }

        public DiFuncType Func { get; set; }

        public bool ValueNegation { get; set; }
    }

    private sealed class CylinderFile
    {
        public List<CylinderRow>? Cylinders { get; set; }
    }

    private sealed class CylinderRow
    {
        public string? Name { get; set; }

        public string? ExtendOutput { get; set; }

        public string? RetractOutput { get; set; }

        public string? ExtendInput { get; set; }

        public string? RetractInput { get; set; }
    }

    private sealed class GroupFile
    {
        public List<GroupRow>? Groups { get; set; }
    }

    private sealed class GroupRow
    {
        public string? Name { get; set; }

        public List<string>? Axes { get; set; }
    }
}
