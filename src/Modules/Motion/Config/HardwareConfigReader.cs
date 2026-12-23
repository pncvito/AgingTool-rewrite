using System.Globalization;
using System.Text.Json;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Motion;

/// <summary>
/// 读取 ConfigHardware 目录。文件名大小写不敏感。不读 Point/ 与 PointRecipeNameSetting.json。
/// 同时接受本仓库夹具的列表布局，以及现场常见的字典布局和 Newtonsoft <c>$type</c>。
/// </summary>
internal static class HardwareConfigReader
{
    public const string MotionCardFileName = "MC.json";
    public const string AxisFileName = "Axis.Json";
    public const string SpeedFileName = "Speed.json";
    public const string DigitalInputFileName = "DI.json";
    public const string DigitalOutputFileName = "DO.json";
    public const string CylinderFileName = "Cylinder.Json";
    public const string AxisGroupFileName = "AxisGroup.Json";
    public const string MachineSettingFileName = "MachineSetting.Json";
    public const string MachineTypeFileName = "MachineType.json";

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static HardwareConfigLoad Load(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
        {
            return HardwareConfigLoad.Fail($"硬件配置目录不存在：{directory}");
        }

        try
        {
            var cardPath = FindFile(directory, MotionCardFileName);
            if (cardPath is null)
            {
                return HardwareConfigLoad.Fail($"缺少 {MotionCardFileName}。");
            }

            var axisPath = FindFile(directory, AxisFileName);
            if (axisPath is null)
            {
                return HardwareConfigLoad.Fail($"缺少 {AxisFileName}。");
            }

            var speedPath = FindFile(directory, SpeedFileName);
            if (speedPath is null)
            {
                return HardwareConfigLoad.Fail($"缺少 {SpeedFileName}。");
            }

            using var cardDoc = Parse(cardPath, MotionCardFileName);
            var card = cardDoc.RootElement;
            if (card.ValueKind != JsonValueKind.Object)
            {
                return HardwareConfigLoad.Fail($"{MotionCardFileName} 不是对象。");
            }

            var controllerType = ReadTypeName(card);
            if (string.IsNullOrWhiteSpace(controllerType))
            {
                return HardwareConfigLoad.Fail($"{MotionCardFileName} 缺少 $type。");
            }

            if (!TryMapCard(controllerType, out var kind))
            {
                return HardwareConfigLoad.Fail($"不支持的板卡类型：{controllerType}");
            }

            var autoOpen = ReadBool(card, true, "AutoOpen");
            var ip = ReadString(card, "IP", "Ip", "Address") ?? "";
            var cardNo = (ushort)Math.Clamp(ReadInt(card, 0, "CardNo", "ConnectNo", "CardNum"), 0, 15);
            var cardEquiv = ReadDouble(card, 1, "Equiv", "PulseEquiv", "Gear");
            if (cardEquiv <= 0)
            {
                cardEquiv = 1;
            }

            using var axisDoc = Parse(axisPath, AxisFileName);
            var axes = ReadAxes(axisDoc.RootElement, cardEquiv);
            if (axes.Count == 0)
            {
                return HardwareConfigLoad.Fail($"{AxisFileName} 没有轴。");
            }

            using var speedDoc = Parse(speedPath, SpeedFileName);
            var speeds = ReadSpeeds(speedDoc.RootElement);
            if (speeds.Count == 0)
            {
                return HardwareConfigLoad.Fail($"{SpeedFileName} 没有速度档。");
            }

            var inputs = ReadOptionalIo(directory, DigitalInputFileName, inputs: true);
            var outputs = ReadOptionalOutputs(directory);
            var cylinders = ReadOptionalCylinders(directory);
            var groups = ReadOptionalGroups(directory, axes);
            var setting = ReadMachineSetting(directory);
            var machineType = ReadMachineType(directory);

            var axisEquiv = new Dictionary<int, double>();
            foreach (var axis in axes)
            {
                axisEquiv[axis.Channel] = axis.Equiv > 0 ? axis.Equiv : cardEquiv;
            }

            if (kind == LeadshineCardKind.Dmc)
            {
                var iniPath = FindFile(directory, HardwareDefaults.EmcConfigFileName);
                if (iniPath is null)
                {
                    return HardwareConfigLoad.Fail($"EMC 板卡缺少 {HardwareDefaults.EmcConfigFileName}。");
                }

                ApplyEmcEquiv(iniPath, axisEquiv, axes);
            }

            var resolvedAxes = axes.Select(axis => new HardwareAxis
            {
                Name = axis.Name,
                Channel = axis.Channel,
                HomeKind = axis.HomeKind,
                HomeOrder = axis.HomeOrder,
                HomeDirection = axis.HomeDirection,
                HomeMode = axis.HomeMode,
                Equiv = axisEquiv.TryGetValue(axis.Channel, out var equiv) ? equiv : cardEquiv,
            }).ToArray();

            return HardwareConfigLoad.Ok(new HardwareConfig
            {
                Directory = Path.GetFullPath(directory),
                ControllerType = controllerType,
                CardKind = kind,
                AutoOpen = autoOpen,
                Ip = ip,
                CardNo = cardNo,
                Equiv = cardEquiv,
                MachineId = setting.MachineId,
                MachineName = setting.MachineName,
                MachineType = machineType,
                IsDoorEnable = setting.IsDoorEnable,
                IsGratingEnable = setting.IsGratingEnable,
                Axes = resolvedAxes,
                Speeds = speeds,
                DigitalInputs = inputs,
                DigitalOutputs = outputs,
                Cylinders = cylinders,
                AxisGroups = groups,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or FormatException)
        {
            return HardwareConfigLoad.Fail($"硬件配置无法读取：{ex.Message}");
        }
    }

    internal static string? FindFile(string directory, string fileName)
    {
        var exact = Path.Combine(directory, fileName);
        if (File.Exists(exact))
        {
            return exact;
        }

        foreach (var path in Directory.EnumerateFiles(directory))
        {
            if (string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
        }

        return null;
    }

    private static JsonDocument Parse(string path, string fileName)
    {
        try
        {
            return JsonDocument.Parse(File.ReadAllText(path), DocumentOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{fileName} 无法解析：{ex.Message}", ex);
        }
    }

    private static string ReadTypeName(JsonElement card)
    {
        var raw = ReadString(card, "$type", "Type", "CardType") ?? "";
        var comma = raw.IndexOf(',');
        if (comma >= 0)
        {
            raw = raw[..comma];
        }

        var dot = raw.LastIndexOf('.');
        if (dot >= 0 && dot < raw.Length - 1)
        {
            raw = raw[(dot + 1)..];
        }

        return raw.Trim();
    }

    private static bool TryMapCard(string type, out LeadshineCardKind kind)
    {
        var token = type.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (ContainsAny(token, "EMC", "DMC", "EMC5000"))
        {
            kind = LeadshineCardKind.Dmc;
            return true;
        }

        if (ContainsAny(token, "BAC", "SMC", "BAC632", "SMC300", "SMC304"))
        {
            kind = LeadshineCardKind.Smc;
            return true;
        }

        kind = LeadshineCardKind.Smc;
        return false;
    }

    private static List<HardwareAxis> ReadAxes(JsonElement root, double defaultEquiv)
    {
        var rows = EnumerateNamedRows(root, "Axes", "Axis", "Items");
        var axes = new List<HardwareAxis>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var channels = new HashSet<int>();
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "AxisName", "Axis") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidDataException($"{AxisFileName} 有缺少名称的轴。");
            }

            name = name.Trim();
            if (!names.Add(name))
            {
                throw new InvalidDataException($"{AxisFileName} 的轴名重复：{name}");
            }

            var channel = ReadInt(row, axes.Count, "Channel", "AxisNo", "AxisIndex", "Index", "No");
            if (!channels.Add(channel))
            {
                throw new InvalidDataException($"{AxisFileName} 的轴通道重复：{channel}");
            }

            if (!TryReadHomeKind(row, out var homeKind))
            {
                throw new InvalidDataException($"{AxisFileName} 的 {name} 缺少可识别的回零类型。");
            }

            var homeOrder = ReadInt(row, 0, "HomeOrder", "HomeSeq", "HomeIndex");
            var homeDir = (ushort)Math.Clamp(ReadInt(row, 0, "HomeDir", "HomeDirection", "Home_Dir"), 0, 1);
            var homeMode = (ushort)Math.Clamp(ReadInt(row, 1, "HomeMode", "Home_Mode", "HomeTypeMode"), 0, 35);
            var equiv = ReadDouble(row, defaultEquiv, "Equiv", "PulseEquiv", "Gear");
            axes.Add(new HardwareAxis
            {
                Name = name,
                Channel = channel,
                HomeKind = homeKind,
                HomeOrder = homeOrder,
                HomeDirection = homeDir,
                HomeMode = homeMode == 0 ? (ushort)1 : homeMode,
                Equiv = equiv > 0 ? equiv : defaultEquiv,
            });
        }

        return axes;
    }

    private static bool TryReadHomeKind(JsonElement row, out AxisHomeKind kind)
    {
        if (TryGet(row, out var value, "HomeKind", "AxisType", "EncoderType", "HomeType", "MotorType", "Type"))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            {
                if (number is >= 0 and <= 2)
                {
                    kind = (AxisHomeKind)number;
                    return true;
                }
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return TryMapHomeKind(value.GetString(), out kind);
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                kind = value.GetBoolean() ? AxisHomeKind.AbsoluteEncoder : AxisHomeKind.Pulse;
                return true;
            }
        }

        if (ReadBool(row, false, "IsAbsolute", "Absolute", "AbsEncoder"))
        {
            kind = AxisHomeKind.AbsoluteEncoder;
            return true;
        }

        if (ReadBool(row, false, "IsEtherCat", "EtherCat", "IsBus"))
        {
            kind = AxisHomeKind.EtherCatServo;
            return true;
        }

        kind = AxisHomeKind.Pulse;
        return TryGet(row, out _, "Channel", "AxisNo", "AxisIndex", "Name", "AxisName");
    }

    private static bool TryMapHomeKind(string? text, out AxisHomeKind kind)
    {
        kind = AxisHomeKind.Pulse;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var token = text.Trim();
        if (ContainsAny(token, "Absolute", "AbsEncoder", "绝对值", "Abs"))
        {
            kind = AxisHomeKind.AbsoluteEncoder;
            return true;
        }

        if (ContainsAny(token, "EtherCat", "EtherCAT", "总线", "BusServo", "Nmc"))
        {
            kind = AxisHomeKind.EtherCatServo;
            return true;
        }

        if (ContainsAny(token, "Pulse", "Step", "脉冲", "Stepper"))
        {
            kind = AxisHomeKind.Pulse;
            return true;
        }

        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            && number is >= 0 and <= 2)
        {
            kind = (AxisHomeKind)number;
            return true;
        }

        return Enum.TryParse(token, ignoreCase: true, out kind);
    }

    private static List<SpeedProfile> ReadSpeeds(JsonElement root)
    {
        var rows = EnumerateNamedRows(root, "Speeds", "Speed", "Items");
        var speeds = new List<SpeedProfile>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "SpeedName") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidDataException($"{SpeedFileName} 有缺少名称的速度档。");
            }

            name = name.Trim();
            if (!names.Add(name))
            {
                throw new InvalidDataException($"{SpeedFileName} 的速度档重复：{name}");
            }

            speeds.Add(new SpeedProfile
            {
                Name = name,
                MoveVel = ReadDouble(row, 0, "MoveVel", "Vel", "Speed", "WorkVel"),
                MaxVel = ReadDouble(row, 0, "MaxVel", "MaxSpeed", "LimitVel"),
            });
        }

        return speeds;
    }

    private static List<DiInfo> ReadOptionalIo(string directory, string fileName, bool inputs)
    {
        var path = FindFile(directory, fileName);
        if (path is null)
        {
            return [];
        }

        using var doc = Parse(path, fileName);
        var rows = EnumerateNamedRows(doc.RootElement, inputs ? "Inputs" : "Outputs", "DI", "Items", "Points");
        var list = new List<DiInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "IoName", "PointName") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name.Trim()))
            {
                throw new InvalidDataException($"{fileName} 的输入名无效或重复。");
            }

            list.Add(new DiInfo
            {
                Name = name.Trim(),
                Channel = ReadInt(row, list.Count, "Channel", "Bit", "Index", "No", "IoNo"),
                Func = ReadFunc(row),
                ValueNegation = ReadBool(row, false, "ValueNegation", "Negation", "Invert"),
            });
        }

        return list;
    }

    private static List<DoInfo> ReadOptionalOutputs(string directory)
    {
        var path = FindFile(directory, DigitalOutputFileName);
        if (path is null)
        {
            return [];
        }

        using var doc = Parse(path, DigitalOutputFileName);
        var rows = EnumerateNamedRows(doc.RootElement, "Outputs", "DO", "Items", "Points");
        var list = new List<DoInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "IoName", "PointName") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name.Trim()))
            {
                throw new InvalidDataException($"{DigitalOutputFileName} 的输出名无效或重复。");
            }

            list.Add(new DoInfo
            {
                Name = name.Trim(),
                Channel = ReadInt(row, list.Count, "Channel", "Bit", "Index", "No", "IoNo"),
                ValueNegation = ReadBool(row, false, "ValueNegation", "Negation", "Invert"),
            });
        }

        return list;
    }

    private static DiFuncType ReadFunc(JsonElement row)
    {
        if (!TryGet(row, out var value, "Func", "DiFuncType", "Function", "Fun"))
        {
            return DiFuncType.None;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            && number is >= 0 and <= 7)
        {
            return (DiFuncType)number;
        }

        if (value.ValueKind == JsonValueKind.String
            && Enum.TryParse<DiFuncType>(value.GetString(), ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return DiFuncType.None;
    }

    private static List<CylinderInfo> ReadOptionalCylinders(string directory)
    {
        var path = FindFile(directory, CylinderFileName);
        if (path is null)
        {
            return [];
        }

        using var doc = Parse(path, CylinderFileName);
        var rows = EnumerateNamedRows(doc.RootElement, "Cylinders", "Cylinder", "Items");
        var list = new List<CylinderInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "CylinderName") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name.Trim()))
            {
                throw new InvalidDataException($"{CylinderFileName} 的气缸名无效或重复。");
            }

            list.Add(new CylinderInfo
            {
                Name = name.Trim(),
                ExtendOutput = ReadString(row, "ExtendOutput", "OutOn", "DoExtend", "ExtendDo"),
                RetractOutput = ReadString(row, "RetractOutput", "OutOff", "DoRetract", "RetractDo"),
                ExtendInput = ReadString(row, "ExtendInput", "InOn", "DiExtend", "ExtendDi"),
                RetractInput = ReadString(row, "RetractInput", "InOff", "DiRetract", "RetractDi"),
            });
        }

        return list;
    }

    private static List<AxisGroupInfo> ReadOptionalGroups(string directory, List<HardwareAxis> axes)
    {
        var path = FindFile(directory, AxisGroupFileName);
        if (path is null)
        {
            return [];
        }

        using var doc = Parse(path, AxisGroupFileName);
        var rows = EnumerateNamedRows(doc.RootElement, "Groups", "AxisGroups", "Items");
        var list = new List<AxisGroupInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var axisNames = axes.Select(axis => axis.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "GroupName") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name.Trim()))
            {
                throw new InvalidDataException($"{AxisGroupFileName} 的轴组名无效或重复。");
            }

            var members = ReadAxisMembers(row, axisNames);
            list.Add(new AxisGroupInfo
            {
                Name = name.Trim(),
                Axes = members,
            });
        }

        return list;
    }

    private static List<string> ReadAxisMembers(JsonElement row, HashSet<string> axisNames)
    {
        if (row.ValueKind == JsonValueKind.Array)
        {
            return ReadNameArray(row, axisNames);
        }

        if (TryGet(row, out var axes, "Axes", "Axis", "Members", "AxisNames"))
        {
            if (axes.ValueKind == JsonValueKind.Array)
            {
                return ReadNameArray(axes, axisNames);
            }
        }

        return [];
    }

    private static List<string> ReadNameArray(JsonElement array, HashSet<string> axisNames)
    {
        var names = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            string? name = item.ValueKind switch
            {
                JsonValueKind.String => item.GetString(),
                JsonValueKind.Object => ReadString(item, "Name", "AxisName", "Axis"),
                JsonValueKind.Number => axisNames.Count == 0 ? item.GetRawText() : null,
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(name))
            {
                names.Add(name.Trim());
            }
        }

        return names;
    }

    private static (string MachineId, string MachineName, bool IsDoorEnable, bool IsGratingEnable) ReadMachineSetting(string directory)
    {
        var path = FindFile(directory, MachineSettingFileName);
        if (path is null)
        {
            return ("", "", false, false);
        }

        using var doc = Parse(path, MachineSettingFileName);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{MachineSettingFileName} 不是对象。");
        }

        return (
            ReadString(root, "MachineId", "MachineID", "Id") ?? "",
            ReadString(root, "MachineName", "Name") ?? "",
            ReadBool(root, false, "IsDoorEnable", "DoorEnable"),
            ReadBool(root, false, "IsGratingEnable", "GratingEnable"));
    }

    private static string ReadMachineType(string directory)
    {
        var path = FindFile(directory, MachineTypeFileName);
        if (path is null)
        {
            return "";
        }

        var text = File.ReadAllText(path).Trim();
        if (text.Length == 0)
        {
            return "";
        }

        if (text[0] is not ('{' or '[' or '"'))
        {
            return text.Trim('"', ' ', '\n', '\r', '\t');
        }

        using var doc = JsonDocument.Parse(text, DocumentOptions);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.String)
        {
            return root.GetString()?.Trim() ?? "";
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            return ReadString(root, "MachineType", "Type", "Name") ?? "";
        }

        return text.Trim('"');
    }

    private static void ApplyEmcEquiv(string iniPath, Dictionary<int, double> axisEquiv, List<HardwareAxis> axes)
    {
        foreach (var raw in File.ReadAllLines(iniPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#' or '[')
            {
                continue;
            }

            var split = line.IndexOf('=');
            if (split <= 0)
            {
                continue;
            }

            var key = line[..split].Trim();
            var valueText = line[(split + 1)..].Trim();
            if (!double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var equiv) || equiv <= 0)
            {
                continue;
            }

            if (int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var channel)
                || TryParseAxisKey(key, out channel))
            {
                axisEquiv[channel] = equiv;
                continue;
            }

            var axis = axes.FirstOrDefault(item => string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase));
            if (axis is not null)
            {
                axisEquiv[axis.Channel] = equiv;
            }
        }
    }

    private static bool TryParseAxisKey(string key, out int channel)
    {
        channel = 0;
        var digits = new string(key.Where(char.IsDigit).ToArray());
        return digits.Length > 0 && int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out channel);
    }

    private static List<(string? NameHint, JsonElement Row)> EnumerateNamedRows(JsonElement root, params string[] arrayNames)
    {
        var rows = new List<(string?, JsonElement)>();
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    rows.Add((null, item));
                }
            }

            return rows;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("配置根节点必须是对象或数组。");
        }

        foreach (var arrayName in arrayNames)
        {
            if (TryGet(root, out var array, arrayName) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        rows.Add((null, item));
                    }
                }

                return rows;
            }
        }

        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("$type", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                rows.Add((property.Name, property.Value));
            }
        }

        return rows;
    }

    private static bool TryGet(JsonElement element, out JsonElement value, params string[] names)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            foreach (var name in names)
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        return false;
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        if (!TryGet(element, out var value, names))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    private static int ReadInt(JsonElement element, int fallback, params string[] names)
    {
        if (!TryGet(element, out var value, names))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
        {
            return number;
        }

        return fallback;
    }

    private static double ReadDouble(JsonElement element, double fallback, params string[] names)
    {
        if (!TryGet(element, out var value, names))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
        {
            return number;
        }

        return fallback;
    }

    private static bool ReadBool(JsonElement element, bool fallback, params string[] names)
    {
        if (!TryGet(element, out var value, names))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt32(out var number) ? number != 0 : fallback,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var flag)
                ? flag
                : value.GetString() is "1" or "是",
            _ => fallback,
        };
    }

    private static bool ContainsAny(string text, params string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
