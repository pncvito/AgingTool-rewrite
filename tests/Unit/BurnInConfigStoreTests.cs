using System.Text;
using System.Text.Json;
using AgingTool.Modules.Recipe;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;
using AgingTool.Tests.Fakes;

namespace AgingTool.Tests.Unit;

public class BurnInConfigStoreTests
{
    [Fact]
    public void Missing_file_returns_defaults_and_does_not_create_a_file()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);

        var result = store.Load();

        Assert.Equal(BurnInLoadStatus.Missing, result.Status);
        Assert.Equal("", result.Message);
        Assert.Equal(BurnInDefaults.RepeatTimes, result.Config.RepeatTimes);
        Assert.Equal(RunMode.Cycle, result.Config.RunMode);
        Assert.Equal(BurnInDefaults.DurationHours, result.Config.DurationHours);
        Assert.False(result.Config.DryRun);
        Assert.Equal(BurnInDefaults.MaxConsecutiveFailures, result.Config.MaxConsecutiveFailures);
        Assert.True(result.Config.StopOnDiAssertFail);
        Assert.True(result.Config.StopOnAxisAlarm);
        Assert.Equal(BurnInDefaults.AccuracyTolerance, result.Config.AccuracyTolerance);
        Assert.Equal(BurnInDefaults.AccuracySampleInterval, result.Config.AccuracySampleInterval);
        Assert.Empty(result.Config.Tasks);
        Assert.Empty(result.Config.MutexGroups);
        Assert.Null(result.Config.EndStep);
        Assert.False(File.Exists(ConfigPath(program.Path)));
    }

    [Fact]
    public void Empty_object_loads_as_defaults()
    {
        using var program = new TempProgram();
        Write(program.Path, "{}");

        var result = Store(program.Path).Load();

        Assert.Equal(BurnInLoadStatus.Loaded, result.Status);
        Assert.Equal(1, result.Config.RepeatTimes);
        Assert.Equal(RunMode.Cycle, result.Config.RunMode);
        Assert.True(result.Config.StopOnDiAssertFail);
        Assert.True(result.Config.EndsAllEnabledAxes);
    }

    [Fact]
    public void Property_names_are_read_without_case_sensitivity()
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "repeatTimes": 7, "runMode": 1, "dryRun": true, "stopOnDiAssertFail": false }""");

        var config = Store(program.Path).Load().Config;

        Assert.Equal(7, config.RepeatTimes);
        Assert.Equal(RunMode.Duration, config.RunMode);
        Assert.True(config.DryRun);
        Assert.False(config.StopOnDiAssertFail);
    }

    [Fact]
    public void Comments_do_not_make_the_file_corrupt()
    {
        using var program = new TempProgram();
        Write(
            program.Path,
            """
            {
              // 现场备注
              "RepeatTimes": 4
            }
            """);

        var result = Store(program.Path).Load();

        Assert.Equal(BurnInLoadStatus.Loaded, result.Status);
        Assert.Equal(4, result.Config.RepeatTimes);
        Assert.False(File.Exists(ConfigPath(program.Path) + BurnInConfigStore.CorruptFileSuffix));
    }

    [Fact]
    public void Utf8_bom_still_loads()
    {
        using var program = new TempProgram();
        var path = ConfigPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var body = Encoding.UTF8.GetBytes("""{ "RepeatTimes": 6 }""");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. body]);

        Assert.Equal(6, Store(program.Path).Load().Config.RepeatTimes);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("123")]
    [InlineData("{ \"RunMode\": \"Cycle\" }")]
    [InlineData("{ \"RepeatTimes\": 1, }")]
    public void Unreadable_json_is_moved_to_corrupt_and_not_replaced(string json)
    {
        using var program = new TempProgram();
        var path = ConfigPath(program.Path);
        var original = Encoding.UTF8.GetBytes(json);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, original);

        var result = Store(program.Path).Load();

        Assert.Equal(BurnInLoadStatus.ResetAfterCorrupt, result.Status);
        Assert.Contains("BurnIn.json.corrupt", result.Message, StringComparison.Ordinal);
        Assert.Equal(BurnInDefaults.RepeatTimes, result.Config.RepeatTimes);
        Assert.False(File.Exists(path));
        Assert.Equal(original, File.ReadAllBytes(path + BurnInConfigStore.CorruptFileSuffix));
    }

    [Fact]
    public void A_second_corrupt_file_keeps_the_previous_backup()
    {
        using var program = new TempProgram();
        var path = ConfigPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + BurnInConfigStore.CorruptFileSuffix, "old-bad");
        File.WriteAllText(path, "{");

        var result = Store(program.Path).Load();

        Assert.Equal(BurnInLoadStatus.ResetAfterCorrupt, result.Status);
        Assert.Equal("{", File.ReadAllText(path + BurnInConfigStore.CorruptFileSuffix));
        Assert.False(File.Exists(path));
        var archived = Directory.GetFiles(Path.GetDirectoryName(path)!, "BurnIn.json.*.corrupt");
        var previous = Assert.Single(archived);
        Assert.Equal("old-bad", File.ReadAllText(previous));
    }

    [Fact]
    public void Legacy_recipe_paths_are_not_read()
    {
        using var program = new TempProgram();
        var legacyRoot = Path.Combine(program.Path, "Burnin.json");
        var legacyDir = Path.Combine(program.Path, "Data", "Recipes");
        Directory.CreateDirectory(legacyDir);
        File.WriteAllText(legacyRoot, """{ "RepeatTimes": 9 }""");
        File.WriteAllText(Path.Combine(legacyDir, "a.json"), """{ "RepeatTimes": 8 }""");

        var result = Store(program.Path).Load();

        Assert.Equal(BurnInLoadStatus.Missing, result.Status);
        Assert.Equal(1, result.Config.RepeatTimes);
        Assert.Equal("""{ "RepeatTimes": 9 }""", File.ReadAllText(legacyRoot));
        Assert.Equal("""{ "RepeatTimes": 8 }""", File.ReadAllText(Path.Combine(legacyDir, "a.json")));
    }

    [Fact]
    public async Task Save_writes_burnin_config_with_numeric_enums_and_file_only_fields()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);
        var config = new BurnInConfig
        {
            RunMode = RunMode.Duration,
            EndStep = [],
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "往复",
                    Axes = [new BurnInAxis { AxisGroup = "G", AxisName = "X", LoadStatus = AxisLoadStatus.Load }],
                },
            ],
        };

        var saved = await store.SaveAsync(config);

        Assert.True(saved.Success, saved.Message);
        var path = ConfigPath(program.Path);
        Assert.True(File.Exists(path));
        Assert.True(Directory.Exists(Path.Combine(program.Path, "Burnin", "Config")));
        Assert.False(Directory.Exists(Path.Combine(program.Path, "BurnIn")));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));

        var text = File.ReadAllText(path);
        Assert.DoesNotContain("\"Duration\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Load\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("NoLoad", text, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(text);
        Assert.Equal(JsonValueKind.Number, document.RootElement.GetProperty("RunMode").ValueKind);
        Assert.Equal(1, document.RootElement.GetProperty("RunMode").GetInt32());
        Assert.Equal(JsonValueKind.Number, document.RootElement.GetProperty("Tasks")[0].GetProperty("Axes")[0].GetProperty("LoadStatus").ValueKind);
        Assert.Equal(1, document.RootElement.GetProperty("Tasks")[0].GetProperty("Axes")[0].GetProperty("LoadStatus").GetInt32());
        Assert.Equal(JsonValueKind.False, document.RootElement.GetProperty("DryRun").ValueKind);
        Assert.Equal(JsonValueKind.True, document.RootElement.GetProperty("StopOnDiAssertFail").ValueKind);
        Assert.Equal(JsonValueKind.True, document.RootElement.GetProperty("StopOnAxisAlarm").ValueKind);
        Assert.Equal(1, document.RootElement.GetProperty("MaxConsecutiveFailures").GetInt32());
        Assert.Equal(JsonValueKind.Array, document.RootElement.GetProperty("MutexGroups").ValueKind);
        Assert.Equal(0, document.RootElement.GetProperty("EndStep").GetArrayLength());

        var loaded = store.Load();
        Assert.Equal(BurnInLoadStatus.Loaded, loaded.Status);
        Assert.Equal(RunMode.Duration, loaded.Config.RunMode);
        Assert.True(loaded.Config.SkipsFinishMove);
        Assert.Equal(AxisLoadStatus.Load, loaded.Config.Tasks[0].Axes[0].LoadStatus);
    }

    [Fact]
    public async Task EndStep_null_stays_null()
    {
        using var program = new TempProgram();
        var saved = await Store(program.Path).SaveAsync(new BurnInConfig { EndStep = null });

        Assert.True(saved.Success, saved.Message);
        using var document = JsonDocument.Parse(File.ReadAllText(ConfigPath(program.Path)));
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("EndStep").ValueKind);
        var loaded = Store(program.Path).Load().Config;
        Assert.Null(loaded.EndStep);
        Assert.True(loaded.EndsAllEnabledAxes);
    }

    [Fact]
    public async Task Sample_file_is_the_canonical_document_and_round_trips_unchanged()
    {
        var fixture = File.ReadAllBytes(SamplePath());
        using (var seeded = new TempProgram())
        {
            var store = Store(seeded.Path);
            var written = await store.SaveAsync(RichSample());
            Assert.True(written.Success, written.Message);
            AssertSameText(fixture, File.ReadAllBytes(ConfigPath(seeded.Path)));
        }

        using var program = new TempProgram();
        var path = ConfigPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, fixture);
        var reload = Store(program.Path);
        var loaded = reload.Load();
        Assert.Equal(BurnInLoadStatus.Loaded, loaded.Status);

        var saved = await reload.SaveAsync(loaded.Config);
        Assert.True(saved.Success, saved.Message);
        AssertSameText(fixture, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Save_keeps_file_only_fields_when_repeat_times_changes()
    {
        using var program = new TempProgram();
        var path = ConfigPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, File.ReadAllBytes(SamplePath()));
        var store = Store(program.Path);
        var config = store.Load().Config;
        Assert.Equal(2, config.RepeatTimes);
        Assert.True(config.DryRun);
        Assert.Equal(3, config.MaxConsecutiveFailures);
        Assert.False(config.StopOnDiAssertFail);
        Assert.False(config.StopOnAxisAlarm);
        Assert.Null(config.EndStep);
        Assert.Equal("Table", config.MutexGroups[0].GroupName);
        Assert.Equal("Table", config.Tasks[0].Axes[0].MutexGroup);
        Assert.Equal("线体A", config.ExtensionData!["StationNote"].GetString());
        Assert.Equal(RunMode.Duration, config.RunMode);
        Assert.Equal(AxisLoadStatus.Load, config.Tasks[0].Axes[0].LoadStatus);

        config.RepeatTimes = 8;
        var saved = await store.SaveAsync(config);

        Assert.True(saved.Success, saved.Message);
        var again = store.Load().Config;
        Assert.Equal(8, again.RepeatTimes);
        Assert.True(again.DryRun);
        Assert.Equal(3, again.MaxConsecutiveFailures);
        Assert.False(again.StopOnDiAssertFail);
        Assert.False(again.StopOnAxisAlarm);
        Assert.Null(again.EndStep);
        Assert.Equal("Table", again.MutexGroups[0].GroupName);
        Assert.Equal("X", again.MutexGroups[0].Axes[0].AxisName);
        Assert.Equal("Table", again.Tasks[0].Axes[0].MutexGroup);
        Assert.Equal("线体A", again.ExtensionData!["StationNote"].GetString());
        Assert.Equal(3, again.ExtensionData["SchemaRevision"].GetInt32());
        Assert.Equal("往复夹紧", again.Tasks[0].TaskName);
        Assert.Equal(RunMode.Duration, again.RunMode);
        Assert.Equal(AxisLoadStatus.Load, again.Tasks[0].Axes[0].LoadStatus);
        Assert.Equal(AxisLoadStatus.NoLoad, again.Tasks[0].SafeAxes[0].LoadStatus);

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(8, document.RootElement.GetProperty("RepeatTimes").GetInt32());
        Assert.Equal(JsonValueKind.Number, document.RootElement.GetProperty("RunMode").ValueKind);
        Assert.Equal(1, document.RootElement.GetProperty("RunMode").GetInt32());
        Assert.True(document.RootElement.GetProperty("DryRun").GetBoolean());
        Assert.False(document.RootElement.GetProperty("StopOnDiAssertFail").GetBoolean());
        Assert.False(document.RootElement.GetProperty("StopOnAxisAlarm").GetBoolean());
        Assert.Equal(3, document.RootElement.GetProperty("MaxConsecutiveFailures").GetInt32());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("EndStep").ValueKind);
        Assert.Equal("Table", document.RootElement.GetProperty("MutexGroups")[0].GetProperty("GroupName").GetString());
        Assert.Equal("线体A", document.RootElement.GetProperty("StationNote").GetString());
    }

    [Fact]
    public async Task Save_rejects_a_cylinder_do_clash_and_leaves_the_file()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);
        var created = await store.SaveAsync(RichSample());
        Assert.True(created.Success, created.Message);
        var path = ConfigPath(program.Path);
        var before = File.ReadAllBytes(path);
        var bad = RichSample();
        bad.Tasks[0].DoSignals.Add(new BurnInDoSignal { DoName = "Clamp" });

        var result = await store.SaveAsync(bad);

        Assert.False(result.Success);
        Assert.Contains("同一输出", result.Message, StringComparison.Ordinal);
        Assert.Contains("步骤「往复夹紧」", result.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(path));
        var validation = new BurnInConfigValidator().Validate(bad);
        var error = Assert.Single(validation.Errors);
        Assert.Equal(0, error.TaskIndex);
        Assert.Equal("往复夹紧", error.TaskName);
    }

    [Fact]
    public async Task Save_rejects_when_the_validator_fails_and_does_not_create_a_file()
    {
        using var program = new TempProgram();
        var store = Store(program.Path, validator: new RejectingValidator());

        var result = await store.SaveAsync(new BurnInConfig());

        Assert.False(result.Success);
        Assert.Contains("同一输出", result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(ConfigPath(program.Path)));
    }

    [Fact]
    public async Task Save_rejects_an_invalid_document_without_replacing_existing_bytes()
    {
        using var program = new TempProgram();
        var path = ConfigPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var original = "keep-me"u8.ToArray();
        File.WriteAllBytes(path, original);

        var result = await Store(program.Path, validator: new RejectingValidator()).SaveAsync(new BurnInConfig());

        Assert.False(result.Success);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(AgingEngineState.Prechecking, "预检")]
    [InlineData(AgingEngineState.Running, "运行")]
    [InlineData(AgingEngineState.Paused, "暂停")]
    [InlineData(AgingEngineState.Stopping, "停止")]
    public async Task Save_rejects_while_aging_is_active_and_leaves_the_file(AgingEngineState state, string expectedWord)
    {
        using var program = new TempProgram();
        var idle = Store(program.Path);
        Assert.True((await idle.SaveAsync(new BurnInConfig { RepeatTimes = 2 })).Success);
        var before = File.ReadAllBytes(ConfigPath(program.Path));

        var result = await Store(program.Path, state).SaveAsync(new BurnInConfig { RepeatTimes = 9 });

        Assert.False(result.Success);
        Assert.Contains(expectedWord, result.Message, StringComparison.Ordinal);
        Assert.Contains("不能保存", result.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(ConfigPath(program.Path)));
        Assert.Equal(2, Store(program.Path).Load().Config.RepeatTimes);
    }

    [Theory]
    [InlineData(AgingEngineState.Idle)]
    [InlineData(AgingEngineState.Stopped)]
    [InlineData(AgingEngineState.Faulted)]
    public async Task Save_is_allowed_when_aging_is_idle_stopped_or_faulted(AgingEngineState state)
    {
        using var program = new TempProgram();

        var result = await Store(program.Path, state).SaveAsync(new BurnInConfig { RepeatTimes = 4 });

        Assert.True(result.Success, result.Message);
        Assert.Equal(4, Store(program.Path).Load().Config.RepeatTimes);
    }

    [Fact]
    public async Task Cancelled_save_does_not_create_a_file()
    {
        using var program = new TempProgram();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store(program.Path).SaveAsync(new BurnInConfig(), cancellation.Token));
        Assert.False(File.Exists(ConfigPath(program.Path)));
    }

    [Fact]
    public async Task Null_config_throws()
    {
        using var program = new TempProgram();

        await Assert.ThrowsAsync<ArgumentNullException>(() => Store(program.Path).SaveAsync(null!));
    }

    private static void AssertSameText(byte[] expected, byte[] actual)
    {
        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(actual));
        Assert.Equal(expected, actual);
    }

    private static string SamplePath() =>
        Path.Combine(TestPaths.RepoRoot(), "tests", "Unit", "Fixtures", "BurnIn.json");

    private static BurnInConfigStore Store(
        string program,
        AgingEngineState state = AgingEngineState.Idle,
        IBurnInConfigValidator? validator = null) =>
        new(validator ?? new BurnInConfigValidator(), () => state, program);

    private static string ConfigPath(string program) =>
        AppPaths.Combine(program, AppPaths.BurnInConfigFile);

    private static void Write(string program, string json)
    {
        var path = ConfigPath(program);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    private static BurnInConfig RichSample() =>
        new()
        {
            RepeatTimes = 2,
            RunMode = RunMode.Duration,
            DurationHours = 1.5,
            DryRun = true,
            MaxConsecutiveFailures = 3,
            StopOnDiAssertFail = false,
            StopOnAxisAlarm = false,
            AccuracyTolerance = 0.5,
            AccuracySampleInterval = 10,
            EndStep = null,
            Tasks =
            [
                new BurnInTask
                {
                    TaskName = "往复夹紧",
                    Enabled = true,
                    Axes =
                    [
                        new BurnInAxis
                        {
                            AxisGroup = "Gantry",
                            AxisIndex = 0,
                            AxisName = "X",
                            StartPos = 0,
                            EndPos = 12.5,
                            SafePos = 1.5,
                            SpeedName = "WorkSpeed",
                            MutexGroup = "Table",
                            Enabled = true,
                            Remark = "水平",
                            LoadStatus = AxisLoadStatus.Load,
                        },
                    ],
                    Cylinders =
                    [
                        new BurnInCylinder
                        {
                            CylinderName = "Clamp",
                            Enabled = true,
                            Remark = "",
                            DelayMs = 500,
                        },
                    ],
                    DiSignals =
                    [
                        new BurnInDiSignal
                        {
                            DiName = "ClampSensor",
                            Enabled = true,
                            Remark = "",
                            SampleSeconds = 4,
                            MinToggleCount = 2,
                            ExpectedLevel = 1,
                        },
                    ],
                    DoSignals =
                    [
                        new BurnInDoSignal
                        {
                            DoName = "Lamp",
                            Enabled = true,
                            Remark = "",
                            DelayMs = 250.5,
                        },
                    ],
                    SafeAxes =
                    [
                        new BurnInAxis
                        {
                            AxisGroup = "Gantry",
                            AxisIndex = 1,
                            AxisName = "Z",
                            StartPos = 0,
                            EndPos = 0,
                            SafePos = 8,
                            SpeedName = "WorkSpeed",
                            MutexGroup = "",
                            Enabled = true,
                            Remark = "",
                            LoadStatus = AxisLoadStatus.NoLoad,
                        },
                    ],
                },
            ],
            MutexGroups =
            [
                new BurnInMutexGroup
                {
                    GroupName = "Table",
                    Axes =
                    [
                        new BurnInAxis
                        {
                            AxisGroup = "Gantry",
                            AxisIndex = 0,
                            AxisName = "X",
                            StartPos = 0,
                            EndPos = 12.5,
                            SafePos = 1.5,
                            SpeedName = "WorkSpeed",
                            MutexGroup = "Table",
                            Enabled = true,
                            Remark = "水平",
                            LoadStatus = AxisLoadStatus.Load,
                        },
                    ],
                },
            ],
            ExtensionData = new Dictionary<string, JsonElement>
            {
                ["StationNote"] = JsonElementOf("\"线体A\""),
                ["SchemaRevision"] = JsonElementOf("3"),
            },
        };

    private static JsonElement JsonElementOf(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class TempProgram : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("agingtool-burnin-");

        public string Path => _directory.FullName;

        public void Dispose() => _directory.Delete(recursive: true);
    }

    private sealed class RejectingValidator : IBurnInConfigValidator
    {
        public BurnInValidationResult Validate(BurnInConfig config) =>
            BurnInValidationResult.Invalid(
            [
                new BurnInValidationError
                {
                    TaskIndex = 2,
                    TaskName = "夹紧",
                    Message = "步骤「夹紧」的气缸「Clamp」与 DO「Clamp」指向同一输出。",
                },
            ]);
    }
}
