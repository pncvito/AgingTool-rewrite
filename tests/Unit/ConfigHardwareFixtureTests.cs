using System.Text.Json;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class ConfigHardwareFixtureTests
{
    [Fact]
    public void Stand_in_fixture_uses_the_spec_file_names_for_machine_1045()
    {
        var location = ConfigHardwareFixture.Location;
        var names = Directory.GetFiles(location)
            .Select(path => Path.GetFileName(path) ?? throw new InvalidOperationException("夹具文件名无效。"))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                ConfigHardwareFixture.AxisFileName,
                ConfigHardwareFixture.AxisGroupFileName,
                ConfigHardwareFixture.CylinderFileName,
                ConfigHardwareFixture.DigitalInputFileName,
                ConfigHardwareFixture.DigitalOutputFileName,
                ConfigHardwareFixture.MotionCardFileName,
                ConfigHardwareFixture.MachineSettingFileName,
                ConfigHardwareFixture.MachineTypeFileName,
                ConfigHardwareFixture.SpeedFileName,
            ],
            names);
        Assert.Empty(Directory.GetDirectories(location));
        Assert.False(File.Exists(Path.Combine(location, ConfigHardwareFixture.EmcEquivFileName)));
        Assert.False(Directory.Exists(Path.Combine(location, "Point")));

        var cardJson = File.ReadAllText(Path.Combine(location, ConfigHardwareFixture.MotionCardFileName));
        var card = JsonSerializer.Deserialize<MotionCardFile>(cardJson, JsonOptions.Default);
        Assert.NotNull(card);
        Assert.Equal("McBAC632E", card.Type);
        Assert.True(card.AutoOpen);
        Assert.NotNull(card.ExtensionData);
        Assert.True(card.ExtensionData.ContainsKey("IP"));
        Assert.True(card.ExtensionData.ContainsKey("CardNo"));
        Assert.True(card.ExtensionData.ContainsKey("Equiv"));

        var settingJson = File.ReadAllText(Path.Combine(location, ConfigHardwareFixture.MachineSettingFileName));
        var setting = JsonSerializer.Deserialize<MachineSettingFile>(settingJson, JsonOptions.Default);
        Assert.NotNull(setting);
        Assert.Equal("1045-001", setting.MachineId);
        Assert.Equal("1045-001", setting.MachineName);
        Assert.False(setting.IsDoorEnable);
        Assert.False(setting.IsGratingEnable);

        var projection = ConfigHardwareFixture.ReadProjection();
        Assert.Equal("1045-001", projection.Machine.MachineId);
        Assert.Equal("EPIQC", projection.Machine.Model);
        Assert.Equal("McBAC632E", projection.Machine.ControllerType);
        Assert.False(projection.IsDoorEnable);
        Assert.False(projection.IsGratingEnable);
        Assert.Contains(projection.Axes, axis => axis.HomeKind == AxisHomeKind.AbsoluteEncoder);
        Assert.Contains(projection.Axes, axis => axis.HomeKind == AxisHomeKind.EtherCatServo);
        Assert.Contains(projection.Axes, axis => axis.HomeKind == AxisHomeKind.Pulse);
        Assert.Contains(projection.DigitalInputs, input => input.Name == "Stop" && input.ValueNegation);
        Assert.Contains(
            projection.DigitalInputs,
            input => input.Name == SafetyInputNames.SafetyCircuitStatus && input.Func == DiFuncType.None);
        Assert.Contains(projection.DigitalOutputs, output => output.Name == ShieldOutputs.GratingShielding);
    }
}
