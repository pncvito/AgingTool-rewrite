using AgingTool.Modules.Motion;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class MotionAdapterFactoryTests
{
    [Fact]
    public void Missing_hardware_directory_uses_unavailable_adapter()
    {
        using var program = new TempProgram();
        var adapter = MotionAdapterFactory.Create(program.Path);

        var unavailable = Assert.IsType<UnavailableMotionAdapter>(adapter);
        Assert.False(string.IsNullOrWhiteSpace(unavailable.LastError));
        Assert.Equal(MotionConnectionState.Disconnected, unavailable.ConnectionState);
    }

    [Theory]
    [InlineData("not json {")]
    [InlineData("{}")]
    [InlineData("""{ "ConfigDirectory": 12 }""")]
    public async Task Invalid_hardware_json_does_not_connect_the_default_board(string json)
    {
        using var program = new TempProgram();
        WriteHardware(program.Path, json);
        var driver = new FakeLeadshineDriver();
        var adapter = MotionAdapterFactory.Create(
            program.Path,
            new FakeLeadshineDriverFactory(driver),
            TimeProvider.System,
            static (_, _) => Task.CompletedTask);

        var unavailable = Assert.IsType<UnavailableMotionAdapter>(adapter);
        Assert.Contains("不使用缺省", unavailable.LastError, StringComparison.Ordinal);
        var connected = await unavailable.ConnectAsync();
        Assert.False(connected.Success);
        Assert.Empty(driver.Calls);
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("BoardInit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Valid_hardware_json_and_loadable_driver_creates_leadshine_adapter()
    {
        using var program = new TempProgram();
        var hardware = Path.Combine(program.Path, "rig");
        CopyFixture(hardware);
        WriteHardware(program.Path, $$"""{ "ConfigDirectory": {{JsonPath(hardware)}} }""");
        var driver = new FakeLeadshineDriver();

        var adapter = MotionAdapterFactory.Create(
            program.Path,
            new FakeLeadshineDriverFactory(driver),
            TimeProvider.System,
            static (_, _) => Task.CompletedTask);

        var leadshine = Assert.IsType<LeadshineMotionAdapter>(adapter);
        var connected = await leadshine.ConnectAsync();
        Assert.True(connected.Success, connected.Message);
        Assert.Equal("1045-001", leadshine.Config.Machine.MachineId);
        Assert.Contains(driver.Calls, call => call.StartsWith("BoardInit", StringComparison.Ordinal));
    }

    [Fact]
    public void Driver_load_failure_uses_unavailable_adapter()
    {
        using var program = new TempProgram();
        var hardware = Path.Combine(program.Path, "rig");
        CopyFixture(hardware);
        WriteHardware(program.Path, $$"""{ "ConfigDirectory": {{JsonPath(hardware)}} }""");
        var driver = new FakeLeadshineDriver { Loaded = false };

        var adapter = MotionAdapterFactory.Create(
            program.Path,
            new FakeLeadshineDriverFactory(driver),
            TimeProvider.System,
            static (_, _) => Task.CompletedTask);

        Assert.IsType<UnavailableMotionAdapter>(adapter);
        Assert.Empty(driver.Calls);
    }

    [Fact]
    public void Native_factory_cannot_load_leadshine_dlls_on_linux()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var factory = new NativeLeadshineDriverFactory();
        Assert.False(factory.CanLoad(LeadshineCardKind.Smc, out var error));
        Assert.Contains("Windows", error, StringComparison.Ordinal);
    }

    private static void WriteHardware(string programDirectory, string json)
    {
        var path = AppPaths.Combine(programDirectory, AppPaths.HardwareFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    private static void CopyFixture(string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(ConfigHardwareFixture.Location))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static string JsonPath(string path) =>
        "\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"";

    private sealed class TempProgram : IDisposable
    {
        public TempProgram()
        {
            Path = Directory.CreateTempSubdirectory("agingtool-motion-").FullName;
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
