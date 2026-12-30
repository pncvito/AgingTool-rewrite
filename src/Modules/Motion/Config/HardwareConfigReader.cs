using System.Globalization;
using System.Text.Json;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Motion;

/// <summary>
/// 读取 ConfigHardware。支持现场 Newtonsoft <c>$type</c>/<c>$values</c> 列表，以及仓库夹具的简化布局。
/// 文件名大小写不敏感。不读 Point/ 与 PointRecipeNameSetting.json。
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
            var cards = EnumerateItems(cardDoc.RootElement, "Cards", "MC");
            if (cards.Count == 0)
            {
                return HardwareConfigLoad.Fail($"{MotionCardFileName} 没有板卡。");
            }

            var card = cards[0].Row;
            var controllerType = ReadItemTypeName(card);
            if (string.IsNullOrWhiteSpace(controllerType))
            {
                return HardwareConfigLoad.Fail($"{MotionCardFileName} 缺少 $type。");
            }

            if (!TryMapCard(controllerType, out var kind))
            {
                return HardwareConfigLoad.Fail($"不支持的板卡类型：{controllerType}");
            }

            var autoOpen = ReadBool(card, true, "AutoOpen");
            var ip = ReadString(card, "Address", "IP", "Ip") ?? "";
            var cardNo = (ushort)Math.Clamp(ReadInt(card, 0, "CardNo", "ConnectNo", "CardNum"), 0, 15);
            var baud = (uint)Math.Max(0, ReadInt(card, 115200, "Baud", "BaudRate"));
            var maxAxis = Math.Max(1, ReadInt(card, 32, "MaxAxis"));
            var maxDi = Math.Max(1, ReadInt(card, 64, "MaxDi", "MaxDI"));
            var maxDo = Math.Max(1, ReadInt(card, 64, "MaxDo", "MaxDO"));
            var equivList = ReadEquivList(card);

            using var axisDoc = Parse(axisPath, AxisFileName);
            var axes = ReadAxes(axisDoc.RootElement, equivList);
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
            var groups = ReadOptionalGroups(directory);
            var setting = ReadMachineSetting(directory);
            var machineType = ReadMachineType(directory);

            string? emcPath = null;
            if (kind == LeadshineCardKind.Dmc)
            {
                emcPath = FindFile(directory, HardwareDefaults.EmcConfigFileName);
                if (emcPath is null)
                {
                    return HardwareConfigLoad.Fail($"EMC 板卡缺少 {HardwareDefaults.EmcConfigFileName}。");
                }

                ApplyEmcEquiv(emcPath, axes);
            }

            return HardwareConfigLoad.Ok(new HardwareConfig
            {
                Directory = Path.GetFullPath(directory),
                ControllerType = controllerType,
                CardKind = kind,
                AutoOpen = autoOpen,
                Ip = ip,
                Baud = baud == 0 ? 115200u : baud,
                CardNo = cardNo,
                MaxAxis = maxAxis,
                MaxDi = maxDi,
                MaxDo = maxDo,
                Equiv = equivList.Count > 0 ? equivList[0] : 1,
                EmcConfigPath = emcPath,
                MachineId = setting.MachineId,
                MachineName = setting.MachineName,
                MachineType = machineType,
                IsDoorEnable = setting.IsDoorEnable,
                IsGratingEnable = setting.IsGratingEnable,
                HasMachineSetting = setting.Present,
                Axes = axes,
                SpeedProfiles = speeds,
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

    private static List<(string? NameHint, JsonElement Row)> EnumerateItems(JsonElement root, params string[] arrayNames)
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

        if (TryGet(root, out var values, "$values") && values.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in values.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    rows.Add((null, item));
                }
            }

            return rows;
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

        if (LooksLikeCardOrSetting(root))
        {
            rows.Add((null, root));
            return rows;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("$type", StringComparison.OrdinalIgnoreCase)
                || property.Name.Equals("$values", StringComparison.OrdinalIgnoreCase))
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

    private static bool LooksLikeCardOrSetting(JsonElement root) =>
        TryGet(root, out _, "$type", "CardNo", "Address", "IP", "MachineId", "MachineName", "IsDoorEnable");

    private static string ReadItemTypeName(JsonElement item)
    {
        var raw = ReadString(item, "$type", "Type", "CardType") ?? "";
        return NormalizeTypeName(raw);
    }

    private static string NormalizeTypeName(string raw)
    {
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
        if (ContainsAny(token, "EMC", "DMC", "EMC5000", "McEMC"))
        {
            kind = LeadshineCardKind.Dmc;
            return true;
        }

        if (ContainsAny(token, "BAC", "SMC", "BAC632", "SMC300", "SMC304", "McBAC", "McSMC"))
        {
            kind = LeadshineCardKind.Smc;
            return true;
        }

        kind = LeadshineCardKind.Smc;
        return false;
    }

    private static List<double> ReadEquivList(JsonElement card)
    {
        var list = new List<double>();
        if (!TryGet(card, out var equiv, "Equiv", "PulseEquiv", "Gear"))
        {
            return list;
        }

        if (equiv.ValueKind == JsonValueKind.Number && equiv.TryGetDouble(out var single) && single > 0)
        {
            list.Add(single);
            return list;
        }

        if (equiv.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in equiv.EnumerateArray())
            {
                list.Add(item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var value) ? value : 0);
            }

            return list;
        }

        if (equiv.ValueKind == JsonValueKind.Object
            && TryGet(equiv, out var values, "$values")
            && values.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in values.EnumerateArray())
            {
                list.Add(item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var value) ? value : 0);
            }
        }

        return list;
    }

    private static List<HardwareAxis> ReadAxes(JsonElement root, List<double> equivList)
    {
        var rows = EnumerateItems(root, "Axes", "Axis", "Items");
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

            var isAbs = ReadBool(row, false, "IsAbsEncoder", "IsAbsolute", "Absolute", "AbsEncoder");
            if (!TryReadHomeKind(row, isAbs, out var homeKind))
            {
                throw new InvalidDataException($"{AxisFileName} 的 {name} 缺少可识别的回零类型。");
            }

            var home = TryGet(row, out var homeProperty, "HomeProperty") && homeProperty.ValueKind == JsonValueKind.Object
                ? homeProperty
                : row;
            var homeMode = ReadInt(home, 0, "Mode", "HomeMode", "Home_Mode");
            var homeDir = ReadInt(home, 0, "MoveDir", "HomeDir", "HomeDirection", "Home_Dir");
            var homeOrder = ReadInt(home, 0, "HomeOrder", "HomeSeq", "HomeIndex");
            var homeOffset = ReadDouble(home, 0, "HomeOffset", "Offset");
            var homeCoordinate = ReadDouble(home, 0, "HomeCoordinate");
            var homeSpeed = ReadString(home, "SpeedName") ?? "";
            var motorType = ReadInt(row, homeKind == AxisHomeKind.Pulse ? 0 : 1, "MotorType");
            var maxVel = ReadDouble(row, 0, "MaxVel", "MaxSpeed");
            var hasSlaveId = TryGet(row, out _, "SlaveId");
            var slaveId = ReadInt(row, 0, "SlaveId");
            var odAddress = ReadInt(row, 0, "Address");
            var subIndex = ReadInt(row, 0, "SubIndex");
            var hasEncoder = ReadBool(row, false, "IsHasEncoder", "HasEncoder");
            var encoderGap = ReadDouble(row, 0.1, "EncoderAndPositionGap");
            var targetGap = ReadDouble(row, 0.001, "TargetAndActPositionGap");
            var encoderDelay = ReadInt(row, 20, "EncoderAndPositionStableDelayMs");
            var equiv = channel >= 0 && channel < equivList.Count && equivList[channel] > 0
                ? equivList[channel]
                : ReadDouble(row, equivList.Count == 1 ? equivList[0] : 1, "Equiv", "PulseEquiv", "Gear");
            if (equiv <= 0)
            {
                equiv = 1;
            }

            axes.Add(new HardwareAxis
            {
                Name = name,
                Channel = channel,
                HomeKind = homeKind,
                HomeOrder = homeOrder,
                HomeMode = homeMode,
                HomeDirection = homeDir,
                HomeOffset = homeOffset,
                HomeCoordinate = homeCoordinate,
                HomeSpeedName = homeSpeed,
                MotorType = motorType,
                IsAbsEncoder = isAbs || homeKind == AxisHomeKind.AbsoluteEncoder,
                MaxVel = maxVel,
                Equiv = equiv,
                OffsetPos = homeCoordinate != 0 ? homeCoordinate : homeOffset,
                HasSlaveId = hasSlaveId,
                SlaveId = slaveId,
                Address = odAddress,
                SubIndex = subIndex,
                IsHasEncoder = hasEncoder,
                EncoderAndPositionGap = encoderGap,
                TargetAndActPositionGap = targetGap,
                EncoderAndPositionStableDelayMs = encoderDelay,
            });
        }

        return axes;
    }

    private static bool TryReadHomeKind(JsonElement row, bool isAbs, out AxisHomeKind kind)
    {
        if (isAbs)
        {
            kind = AxisHomeKind.AbsoluteEncoder;
            return true;
        }

        var typeName = ReadItemTypeName(row);
        if (ContainsAny(typeName, "Abs", "Absolute"))
        {
            kind = AxisHomeKind.AbsoluteEncoder;
            return true;
        }

        if (ContainsAny(typeName, "EtherCat", "EtherCAT", "Bus"))
        {
            kind = AxisHomeKind.EtherCatServo;
            return true;
        }

        if (ContainsAny(typeName, "Pulse", "Step"))
        {
            kind = AxisHomeKind.Pulse;
            return true;
        }

        if (TryGet(row, out var value, "HomeKind", "AxisType", "EncoderType", "HomeType", "Type"))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number is >= 0 and <= 2)
            {
                kind = (AxisHomeKind)number;
                return true;
            }

            if (value.ValueKind == JsonValueKind.String && TryMapHomeKind(value.GetString(), out kind))
            {
                return true;
            }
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

        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number is >= 0 and <= 2)
        {
            kind = (AxisHomeKind)number;
            return true;
        }

        return Enum.TryParse(token, ignoreCase: true, out kind);
    }

    private static List<HardwareSpeed> ReadSpeeds(JsonElement root)
    {
        var rows = EnumerateItems(root, "Speeds", "Speed", "Items");
        var speeds = new List<HardwareSpeed>();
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

            var nested = TryGet(row, out var speed, "Speed") && speed.ValueKind == JsonValueKind.Object ? speed : row;
            var moveVel = ReadDouble(nested, 0, "MoveVel", "Vel", "WorkVel");
            var maxVel = ReadDouble(row, 0, "MaxVel", "MaxSpeed", "LimitVel");
            if (maxVel <= 0)
            {
                maxVel = ReadDouble(nested, moveVel, "MaxVel", "MoveVel");
            }

            speeds.Add(new HardwareSpeed
            {
                Name = name,
                MoveVel = moveVel,
                MaxVel = maxVel,
                StartVel = ReadDouble(nested, 0, "StartVel", "MinVel"),
                StopVel = ReadDouble(nested, 0, "StopVel"),
                Acc = ReadDouble(nested, 0.1, "Acc", "Tacc"),
                Dec = ReadDouble(nested, 0.1, "Dec", "Tdec"),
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
        var rows = EnumerateItems(doc.RootElement, inputs ? "Inputs" : "Outputs", "DI", "Items", "Points");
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
        var rows = EnumerateItems(doc.RootElement, "Outputs", "DO", "Items", "Points");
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
        if (!TryGet(row, out var value, "DiFuncType", "Func", "Function", "Fun"))
        {
            return DiFuncType.None;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number is >= 0 and <= 7)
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
        var rows = EnumerateItems(doc.RootElement, "Cylinders", "Cylinder", "Items");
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
                ExtendOutput = ReadSignalName(row, "DoPush", "ExtendOutput", "OutOn", "DoExtend", "ExtendDo"),
                RetractOutput = ReadSignalName(row, "DoPull", "RetractOutput", "OutOff", "DoRetract", "RetractDo"),
                ExtendInput = ReadSignalName(row, "DiPosi", "ExtendInput", "InOn", "DiExtend", "ExtendDi"),
                RetractInput = ReadSignalName(row, "DiZero", "RetractInput", "InOff", "DiRetract", "RetractDi"),
            });
        }

        return list;
    }

    private static string? ReadSignalName(JsonElement row, params string[] names)
    {
        if (!TryGet(row, out var value, names))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            return ReadString(value, "Name", "IoName", "PointName");
        }

        return null;
    }

    private static List<AxisGroupInfo> ReadOptionalGroups(string directory)
    {
        var path = FindFile(directory, AxisGroupFileName);
        if (path is null)
        {
            return [];
        }

        using var doc = Parse(path, AxisGroupFileName);
        var rows = EnumerateItems(doc.RootElement, "Groups", "AxisGroups", "Items");
        var list = new List<AxisGroupInfo>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (nameHint, row) in rows)
        {
            var name = ReadString(row, "Name", "GroupName") ?? nameHint;
            if (string.IsNullOrWhiteSpace(name) || !names.Add(name.Trim()))
            {
                throw new InvalidDataException($"{AxisGroupFileName} 的轴组名无效或重复。");
            }

            list.Add(new AxisGroupInfo
            {
                Name = name.Trim(),
                Axes = ReadAxisMembers(row),
            });
        }

        return list;
    }

    private static List<string> ReadAxisMembers(JsonElement row)
    {
        if (row.ValueKind == JsonValueKind.Array)
        {
            return ReadNameArray(row);
        }

        if (TryGet(row, out var axes, "AxisNameList", "Axes", "Axis", "Members", "AxisNames"))
        {
            if (axes.ValueKind == JsonValueKind.Array)
            {
                return ReadNameArray(axes);
            }

            if (axes.ValueKind == JsonValueKind.Object
                && TryGet(axes, out var values, "$values")
                && values.ValueKind == JsonValueKind.Array)
            {
                return ReadNameArray(values);
            }
        }

        return [];
    }

    private static List<string> ReadNameArray(JsonElement array)
    {
        var names = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            string? name = item.ValueKind switch
            {
                JsonValueKind.String => item.GetString(),
                JsonValueKind.Object => ReadString(item, "Name", "AxisName", "Axis"),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(name))
            {
                names.Add(name.Trim());
            }
        }

        return names;
    }

    private static (bool Present, string MachineId, string MachineName, bool IsDoorEnable, bool IsGratingEnable) ReadMachineSetting(string directory)
    {
        var path = FindFile(directory, MachineSettingFileName);
        if (path is null)
        {
            return (false, "", "", false, false);
        }

        using var doc = Parse(path, MachineSettingFileName);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{MachineSettingFileName} 不是对象。");
        }

        return (
            true,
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

    private static void ApplyEmcEquiv(string iniPath, List<HardwareAxis> axes)
    {
        var map = axes.ToDictionary(axis => axis.Channel, axis => axis.Equiv);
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
                map[channel] = equiv;
                continue;
            }

            var axis = axes.FirstOrDefault(item => string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase));
            if (axis is not null)
            {
                map[axis.Channel] = equiv;
            }
        }

        for (var i = 0; i < axes.Count; i++)
        {
            var axis = axes[i];
            if (!map.TryGetValue(axis.Channel, out var equiv))
            {
                continue;
            }

            axes[i] = new HardwareAxis
            {
                Name = axis.Name,
                Channel = axis.Channel,
                HomeKind = axis.HomeKind,
                HomeOrder = axis.HomeOrder,
                HomeMode = axis.HomeMode,
                HomeDirection = axis.HomeDirection,
                HomeOffset = axis.HomeOffset,
                HomeCoordinate = axis.HomeCoordinate,
                HomeSpeedName = axis.HomeSpeedName,
                MotorType = axis.MotorType,
                IsAbsEncoder = axis.IsAbsEncoder,
                MaxVel = axis.MaxVel,
                Equiv = equiv,
                OffsetPos = axis.OffsetPos,
                HasSlaveId = axis.HasSlaveId,
                SlaveId = axis.SlaveId,
                Address = axis.Address,
                SubIndex = axis.SubIndex,
                IsHasEncoder = axis.IsHasEncoder,
                EncoderAndPositionGap = axis.EncoderAndPositionGap,
                TargetAndActPositionGap = axis.TargetAndActPositionGap,
                EncoderAndPositionStableDelayMs = axis.EncoderAndPositionStableDelayMs,
            };
        }
    }

    private static bool TryParseAxisKey(string key, out int channel)
    {
        channel = 0;
        var digits = new string(key.Where(char.IsDigit).ToArray());
        return digits.Length > 0 && int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out channel);
    }

    private static bool TryGet(JsonElement element, out JsonElement value, params string[] names)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var name in names)
        {
            foreach (var property in element.EnumerateObject())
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
