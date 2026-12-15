using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class HardwareConfigLocationTests
{
    [Fact]
    public void Missing_file_uses_the_default_directory_without_an_error()
    {
        var program = Directory.CreateTempSubdirectory("agingtool-hw-");
        try
        {
            var location = HardwareConfigLocation.Resolve(program.FullName);

            Assert.Equal(@"D:\MotionConfig\ConfigHardware", location.Directory);
            Assert.Equal(HardwareConfigLocation.DefaultDirectory, location.Directory);
            Assert.Null(location.Error);
            Assert.True(location.IsValid);
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("not json {")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "ConfigDirectory": null }""")]
    [InlineData("""{ "ConfigDirectory": "  " }""")]
    [InlineData("""{ "ConfigDirectory": 12 }""")]
    public void Existing_invalid_file_sets_error_and_keeps_the_default_directory_literal(string json)
    {
        var program = Directory.CreateTempSubdirectory("agingtool-hw-");
        try
        {
            WriteHardware(program.FullName, json);

            var location = HardwareConfigLocation.Resolve(program.FullName);

            Assert.Equal(HardwareConfigLocation.DefaultDirectory, location.Directory);
            Assert.False(location.IsValid);
            var error = location.Error;
            Assert.NotNull(error);
            Assert.Contains("无效", error, StringComparison.Ordinal);
            Assert.Contains("不使用缺省", error, StringComparison.Ordinal);
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    [Fact]
    public void Absolute_ConfigDirectory_is_used_as_written()
    {
        var program = Directory.CreateTempSubdirectory("agingtool-hw-");
        try
        {
            WriteHardware(program.FullName, """{ "ConfigDirectory": "E:\\Motion\\Rig" }""");

            var location = HardwareConfigLocation.Resolve(program.FullName);

            Assert.True(location.IsValid);
            Assert.Equal(@"E:\Motion\Rig", location.Directory);
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("""{ "ConfigDirectory": "rig/board" }""")]
    [InlineData("""{ "ConfigDirectory": "rig\\board" }""")]
    public void Relative_ConfigDirectory_is_resolved_from_the_program_directory(string json)
    {
        var program = Directory.CreateTempSubdirectory("agingtool-hw-");
        try
        {
            WriteHardware(program.FullName, json);

            var location = HardwareConfigLocation.Resolve(program.FullName);

            Assert.True(location.IsValid);
            Assert.Equal(AppPaths.Combine(program.FullName, @"rig/board"), location.Directory);
            Assert.NotEqual(HardwareConfigLocation.DefaultDirectory, location.Directory);
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    [Fact]
    public void ConfigDirectory_name_is_case_insensitive_and_comments_are_allowed()
    {
        var program = Directory.CreateTempSubdirectory("agingtool-hw-");
        try
        {
            WriteHardware(
                program.FullName,
                """
                {
                  // hand edited
                  "configDirectory": "E:\\Boards\\A"
                }
                """);

            var location = HardwareConfigLocation.Resolve(program.FullName);

            Assert.True(location.IsValid);
            Assert.Equal(@"E:\Boards\A", location.Directory);
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    private static void WriteHardware(string programDirectory, string json)
    {
        var path = AppPaths.Combine(programDirectory, AppPaths.HardwareFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }
}
