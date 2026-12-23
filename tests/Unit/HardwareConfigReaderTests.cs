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
