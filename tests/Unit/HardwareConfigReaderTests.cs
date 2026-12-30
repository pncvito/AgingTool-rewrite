using AgingTool.Modules.Motion;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class HardwareConfigReaderTests
{
    [Fact]
    public void Fixture_directory_parses_machine_axes_io_and_shield_outputs()
    {
        var loaded = HardwareConfigReader.Load(ConfigHardwareFixture.Location);

        Assert.True(loaded.Success, loaded.Error);
        var config = loaded.Config!;
        Assert.Equal("McBAC632E", config.ControllerType);
        Assert.Equal(LeadshineCardKind.Smc, config.CardKind);
        Assert.True(config.AutoOpen);
        Assert.Equal("192.168.0.10", config.Ip);
        Assert.Equal(0, config.CardNo);
        Assert.Equal(1000, config.Equiv);
        Assert.Equal("1045-001", config.MachineId);
        Assert.Equal("EPIQC", config.MachineType);
        Assert.False(config.IsDoorEnable);
        Assert.False(config.IsGratingEnable);
        Assert.True(config.HasMachineSetting);
        Assert.Equal(3, config.Axes.Count);
        Assert.Contains(config.Axes, axis => axis.Name == "AbsAxis" && axis.HomeKind == AxisHomeKind.AbsoluteEncoder);
        Assert.Contains(config.Axes, axis => axis.Name == "EcAxis" && axis.HomeKind == AxisHomeKind.EtherCatServo);
        Assert.Contains(config.Axes, axis => axis.Name == "PulseAxis" && axis.HomeKind == AxisHomeKind.Pulse);
        Assert.Contains(config.DigitalInputs, input => input.Name == "Stop" && input.ValueNegation);
        Assert.Contains(config.DigitalOutputs, output => output.Name == ShieldOutputs.SafetyDoorShielding);
        Assert.Contains(config.DigitalOutputs, output => output.Name == ShieldOutputs.GratingShielding);
        Assert.Contains(config.Cylinders, cylinder => cylinder.Name == "Clamp");
        Assert.Contains(config.AxisGroups, group => group.Name == "Carrier" && group.Axes.Count == 3);
        Assert.Contains(config.Speeds, speed => speed.Name == "Move" && speed.MoveVel == 50);
    }

    [Fact]
    public void Field_layout_dictionary_files_and_raw_machine_type_are_accepted()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-hwcfg-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "MC.json"), """
                {
                  "$type": "OptoMotion.McSMC300, OptoMotionLib",
                  "AutoOpen": true,
                  "IP": "192.168.0.20",
                  "CardNo": 1,
                  "Equiv": 500
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "Axis.Json"), """
                {
                  "X": { "AxisNo": 0, "AxisType": "Pulse", "HomeOrder": 1, "HomeDir": 1 },
                  "Y": { "AxisNo": 1, "AxisType": "EtherCAT", "HomeOrder": 2 }
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "Speed.json"), """
                {
                  "WorkSpeed": { "MoveVel": 20, "MaxVel": 40 }
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "DI.json"), """
                {
                  "EStop": { "Channel": 0, "Func": 3 },
                  "SafetyCircuitStatus": { "Channel": 1, "Func": 0 }
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "DO.json"), """
                {
                  "SafetyDoorShielding": { "Channel": 0 },
                  "GratingShielding": { "Channel": 1 }
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "MachineSetting.Json"), """
                { "MachineId": "2001", "MachineName": "LineA", "IsDoorEnable": true, "IsGratingEnable": false }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "MachineType.json"), "EPIQC");
            Directory.CreateDirectory(Path.Combine(directory.FullName, "Point"));
            File.WriteAllText(Path.Combine(directory.FullName, "PointRecipeNameSetting.json"), "{}");

            var loaded = HardwareConfigReader.Load(directory.FullName);

            Assert.True(loaded.Success, loaded.Error);
            var config = loaded.Config!;
            Assert.Equal(LeadshineCardKind.Smc, config.CardKind);
            Assert.Equal("McSMC300", config.ControllerType);
            Assert.Equal("EPIQC", config.MachineType);
            Assert.Equal("2001", config.MachineId);
            Assert.True(config.IsDoorEnable);
            Assert.Equal(2, config.Axes.Count);
            Assert.Equal(AxisHomeKind.Pulse, config.Axes[0].HomeKind);
            Assert.Equal(AxisHomeKind.EtherCatServo, config.Axes[1].HomeKind);
            Assert.Equal("WorkSpeed", Assert.Single(config.Speeds).Name);
            Assert.Equal(2, config.DigitalInputs.Count);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Emc_card_requires_the_pulse_equivalent_ini()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-emc-");
        try
        {
            CopyFixture(directory.FullName);
            File.WriteAllText(Path.Combine(directory.FullName, "MC.json"), """
                { "$type": "McEMC5000E", "AutoOpen": true, "CardNo": 0, "Equiv": 1000 }
                """);

            var missing = HardwareConfigReader.Load(directory.FullName);
            Assert.False(missing.Success);
            Assert.Contains(HardwareDefaults.EmcConfigFileName, missing.Error, StringComparison.Ordinal);

            File.WriteAllText(
                Path.Combine(directory.FullName, HardwareDefaults.EmcConfigFileName),
                """
                [Equiv]
                0=2000
                PulseAxis=2500
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            Assert.Equal(LeadshineCardKind.Dmc, loaded.Config!.CardKind);
            Assert.Equal(2000, loaded.Config.Axes.Single(axis => axis.Channel == 0).Equiv);
            Assert.Equal(2500, loaded.Config.Axes.Single(axis => axis.Name == "PulseAxis").Equiv);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Newtonsoft_type_and_values_layout_loads_production_fields()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-newtonsoft-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "mc.json"), """
                {
                  "$type": "System.Collections.Generic.List`1[[Plugin.IPluginBase, Core]], mscorlib",
                  "$values": [
                    {
                      "$type": "McPlugin.McBAC632E, Plugin.MC.BAC632E",
                      "CardNo": 0,
                      "Address": "192.168.0.10",
                      "Baud": 115200,
                      "MaxAxis": 32,
                      "MaxDi": 64,
                      "MaxDo": 64,
                      "Equiv": { "$type": "System.Double[], mscorlib", "$values": [ 1000, 2000, 3000 ] },
                      "Name": "MC",
                      "PluginName": "BAC632E"
                    }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "axis.json"), """
                {
                  "$type": "System.Collections.Generic.List`1[[Plugin.IPluginBase, Core]], mscorlib",
                  "$values": [
                    {
                      "$type": "AxisPlugin.AxisPulse, Plugin.Axis",
                      "Name": "PulseAxis",
                      "Channel": 0,
                      "ControllerName": "MC",
                      "MotorType": 0,
                      "MaxVel": 100,
                      "IsAbsEncoder": false,
                      "IsHasEncoder": true,
                      "EncoderAndPositionGap": 0.2,
                      "EncoderAndPositionStableDelayMs": 50,
                      "HomeProperty": { "Mode": 0, "MoveDir": 1, "IndexDir": 0, "HomeOffset": 1.5, "HomeCoordinate": 0, "SpeedName": "WorkSpeed", "HomeOrder": 1 }
                    },
                    {
                      "$type": "AxisPlugin.AxisEtherCat, Plugin.Axis",
                      "Name": "EcAxis",
                      "Channel": 1,
                      "MotorType": 2,
                      "IsAbsEncoder": false,
                      "SlaveId": 3,
                      "Address": 24831,
                      "SubIndex": 1,
                      "HomeProperty": { "Mode": 3, "MoveDir": 1, "HomeOffset": 0, "HomeCoordinate": 2.5, "SpeedName": "WorkSpeed", "HomeOrder": 2 }
                    },
                    {
                      "$type": "AxisPlugin.AxisPulse, Plugin.Axis",
                      "Name": "AbsAxis",
                      "Channel": 2,
                      "MotorType": 1,
                      "IsAbsEncoder": true,
                      "SlaveId": 5,
                      "Address": 24831,
                      "SubIndex": 0,
                      "HomeProperty": { "Mode": 0, "MoveDir": 0, "HomeOffset": 0, "HomeCoordinate": 4, "SpeedName": "WorkSpeed", "HomeOrder": 3 }
                    }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "speed.json"), """
                {
                  "$type": "System.Collections.Generic.List`1[[Plugin.IPluginBase, Core]], mscorlib",
                  "$values": [
                    { "$type": "SpeedPlugin.SpeedItem, Plugin", "Name": "WorkSpeed", "Remark": "", "Speed": { "MoveVel": 20, "StartVel": 2, "StopVel": 1, "Acc": 0.2, "Dec": 0.3 } }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "di.json"), """
                {
                  "$values": [
                    { "Name": "EStop", "Channel": 0, "ControllerName": "MC", "ValueNegation": false, "DiFuncType": 3, "PressDuration": 0, "Remark": "" },
                    { "Name": "SafetyCircuitStatus", "Channel": 1, "ValueNegation": false, "DiFuncType": 0 }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "do.json"), """
                {
                  "$values": [
                    { "Name": "SafetyDoorShielding", "Channel": 0, "ValueNegation": false },
                    { "Name": "GratingShielding", "Channel": 1, "ValueNegation": false }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "cylinder.json"), """
                {
                  "$values": [
                    {
                      "Name": "Clamp",
                      "DiZero": { "Name": "ClampRetracted", "Channel": 8, "ValueNegation": false, "Controller": {} },
                      "DiPosi": { "Name": "ClampExtended", "Channel": 7, "ValueNegation": false, "Controller": {} },
                      "DoPush": { "Name": "ClampExtend", "Channel": 6, "ValueNegation": false, "Controller": {} },
                      "DoPull": { "Name": "ClampRetract", "Channel": 7, "ValueNegation": false, "Controller": {} }
                    }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "axisgroup.json"), """
                {
                  "$values": [
                    { "GroupName": "AxisGroup", "Name": "Holder", "AxisNum": 2, "McName": "MC", "AxisNameList": { "$values": [ "PulseAxis", "EcAxis", null, "" ] } },
                    { "GroupName": "AxisGroup", "Name": "Stage", "AxisNum": 1, "McName": "MC", "AxisNameList": { "$values": [ "AbsAxis" ] } }
                  ]
                }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "MachineSetting.Json"), """
                { "MachineId": "1045-001", "MachineName": "1045-001", "IsDoorEnable": false, "IsGratingEnable": false, "IsFoldingDoorEnable": false, "FlickerFrequency": 1, "BuzzerFrequency": 1 }
                """);
            File.WriteAllText(Path.Combine(directory.FullName, "MachineType.json"), "EPIQC");

            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var config = loaded.Config!;
            Assert.Equal("McBAC632E", config.ControllerType);
            Assert.Equal(LeadshineCardKind.Smc, config.CardKind);
            Assert.Equal("192.168.0.10", config.Ip);
            Assert.Equal(115200u, config.Baud);
            Assert.Equal(64, config.MaxDi);
            Assert.Equal(1000, config.Axes.Single(axis => axis.Channel == 0).Equiv);
            Assert.Equal(2000, config.Axes.Single(axis => axis.Channel == 1).Equiv);
            Assert.Equal(3000, config.Axes.Single(axis => axis.Channel == 2).Equiv);
            var pulse = config.Axes.Single(axis => axis.Name == "PulseAxis");
            Assert.Equal(0, pulse.HomeMode);
            Assert.Equal(1, pulse.HomeDirection);
            Assert.Equal(1.5, pulse.HomeOffset);
            Assert.Equal("WorkSpeed", pulse.HomeSpeedName);
            Assert.Equal(AxisHomeKind.EtherCatServo, config.Axes.Single(axis => axis.Name == "EcAxis").HomeKind);
            Assert.Equal(2, config.Axes.Single(axis => axis.Name == "EcAxis").MotorType);
            Assert.True(config.Axes.Single(axis => axis.Name == "AbsAxis").IsAbsEncoder);
            Assert.Equal(0, config.Axes.Single(axis => axis.Name == "AbsAxis").OffsetPos);
            Assert.Equal(4, config.Axes.Single(axis => axis.Name == "AbsAxis").HomeCoordinate);
            Assert.True(config.Axes.Single(axis => axis.Name == "AbsAxis").HasSlaveId);
            Assert.Equal(5, config.Axes.Single(axis => axis.Name == "AbsAxis").SlaveId);
            Assert.Equal(24831, config.Axes.Single(axis => axis.Name == "EcAxis").Address);
            Assert.Equal(1, config.Axes.Single(axis => axis.Name == "EcAxis").SubIndex);
            Assert.True(config.Axes.Single(axis => axis.Name == "PulseAxis").IsHasEncoder);
            Assert.Equal(0.2, config.Axes.Single(axis => axis.Name == "PulseAxis").EncoderAndPositionGap);
            Assert.Equal(50, config.Axes.Single(axis => axis.Name == "PulseAxis").EncoderAndPositionStableDelayMs);
            Assert.Equal(0.001, config.Axes.Single(axis => axis.Name == "EcAxis").TargetAndActPositionGap);
            Assert.Equal(0.1, config.Axes.Single(axis => axis.Name == "EcAxis").EncoderAndPositionGap);
            Assert.Equal(20, config.Axes.Single(axis => axis.Name == "EcAxis").EncoderAndPositionStableDelayMs);
            Assert.True(config.HasMachineSetting);
            var speed = Assert.Single(config.SpeedProfiles);
            Assert.Equal(20, speed.MoveVel);
            Assert.Equal(2, speed.StartVel);
            Assert.Equal(0.2, speed.Acc);
            Assert.Equal(0.3, speed.Dec);
            Assert.Equal("ClampRetracted", Assert.Single(config.Cylinders).RetractInput);
            Assert.Equal("ClampExtend", config.Cylinders[0].ExtendOutput);
            Assert.Equal(2, config.AxisGroups.Count);
            Assert.Equal("Holder", config.AxisGroups[0].Name);
            Assert.Equal(["PulseAxis", "EcAxis"], config.AxisGroups[0].Axes);
            Assert.Equal("Stage", config.AxisGroups[1].Name);
            Assert.Equal(10, LeadshineHomeMode.ForPulse(0));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Missing_machine_setting_is_tracked()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-nosetting-");
        try
        {
            CopyFixture(directory.FullName);
            File.Delete(Path.Combine(directory.FullName, "MachineSetting.Json"));
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            Assert.False(loaded.Config!.HasMachineSetting);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Absolute_encoder_offset_comes_from_home_offset_even_when_home_coordinate_is_nonzero()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-absoffset-");
        try
        {
            CopyFixture(directory.FullName);
            File.WriteAllText(Path.Combine(directory.FullName, "Axis.Json"), """
                {
                  "Axes": [
                    {
                      "Name": "AbsAxis",
                      "Channel": 0,
                      "HomeKind": "AbsoluteEncoder",
                      "HomeOrder": 1,
                      "IsAbsEncoder": true,
                      "HomeProperty": { "HomeOffset": 1.25, "HomeCoordinate": 9 }
                    }
                  ]
                }
                """);
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.True(loaded.Success, loaded.Error);
            var axis = Assert.Single(loaded.Config!.Axes);
            Assert.Equal(1.25, axis.HomeOffset);
            Assert.Equal(9, axis.HomeCoordinate);
            Assert.Equal(1.25, axis.OffsetPos);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Missing_required_file_fails_without_a_config()
    {
        var directory = Directory.CreateTempSubdirectory("agingtool-missing-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "MC.json"), """{ "$type": "McBAC632E" }""");
            var loaded = HardwareConfigReader.Load(directory.FullName);
            Assert.False(loaded.Success);
            Assert.Contains("Axis.Json", loaded.Error, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void CopyFixture(string destination)
    {
        foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
    }
}
