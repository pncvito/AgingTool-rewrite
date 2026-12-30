using System.Text;
using System.Text.Json;
using AgingTool.Modules.Motion;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class AxisTravelStoreTests
{
    [Fact]
    public void Missing_file_returns_an_empty_dictionary_and_does_not_create_a_file()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);

        var loaded = store.Load();

        Assert.Empty(loaded);
        Assert.False(File.Exists(TravelPath(program.Path)));
        Assert.False(Directory.Exists(Path.Combine(program.Path, "Data")));
    }

    [Fact]
    public void Empty_object_loads_as_no_axes()
    {
        using var program = new TempProgram();
        Write(program.Path, "{}");

        Assert.Empty(Store(program.Path).Load());
    }

    [Fact]
    public void Existing_FindLimit_source_still_loads()
    {
        using var program = new TempProgram();
        Write(
            program.Path,
            """
            {
              "X": { "Min": -1.5, "Max": 20, "Source": "FindLimit" }
            }
            """);

        var loaded = Store(program.Path).Load();

        Assert.Equal("FindLimit", loaded["X"].Source);
        Assert.Equal(-1.5, loaded["X"].Min);
        Assert.Equal(20, loaded["X"].Max);
    }

    [Fact]
    public void Reads_min_max_and_optional_fields()
    {
        using var program = new TempProgram();
        Write(
            program.Path,
            """
            {
              "X": {
                "Min": -1.5,
                "Max": 20,
                "Source": "FindLimit",
                "UpdatedAt": "2026-12-14T10:05:00+08:00",
                "Note": "现场"
              },
              "Y": { "Min": 0, "Max": 0 }
            }
            """);

        var loaded = Store(program.Path).Load();

        Assert.Equal(2, loaded.Count);
        Assert.Equal(-1.5, loaded["X"].Min);
        Assert.Equal(20, loaded["X"].Max);
        Assert.Equal("FindLimit", loaded["X"].Source);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 10, 5, 0, TimeSpan.FromHours(8)), loaded["X"].UpdatedAt);
        Assert.Equal("现场", loaded["X"].ExtensionData!["Note"].GetString());
        Assert.Equal(0, loaded["Y"].Min);
        Assert.Equal(0, loaded["Y"].Max);
        Assert.Null(loaded["Y"].Source);
        Assert.Null(loaded["Y"].UpdatedAt);
    }

    [Fact]
    public void Property_and_axis_names_are_read_without_case_sensitivity()
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "x": { "min": 1, "MAX": 4, "source": "hand" } }""");

        var loaded = Store(program.Path).Load();

        Assert.True(loaded.ContainsKey("X"));
        Assert.Equal(1, loaded["X"].Min);
        Assert.Equal(4, loaded["X"].Max);
        Assert.Equal("hand", loaded["x"].Source);
    }

    [Fact]
    public void Line_and_block_comments_are_readable()
    {
        using var program = new TempProgram();
        Write(
            program.Path,
            """
            {
              // 现场软行程
              "X": {
                /* 寻限位结果 */
                "Min": 2,
                "Max": 18
              }
            }
            """);

        var axis = Store(program.Path).Load()["X"];

        Assert.Equal(2, axis.Min);
        Assert.Equal(18, axis.Max);
    }

    [Theory]
    [InlineData("""{ "X": { "Min": 0, "Max": 1, }, }""")]
    [InlineData("""{ "X": { "Min": 0, "Max": 1, } }""")]
    [InlineData("""{ "X": { "Min": 0, "Max": 1 }, }""")]
    [InlineData("""
        {
          // 手改
          "X": {
            /* 寻限位 */
            "Min": 0,
            "Max": 1,
          },
          "Y": { "Min": 2, "Max": 3, },
        }
        """)]
    public void Trailing_commas_are_readable(string json)
    {
        using var program = new TempProgram();
        Write(program.Path, json);

        var loaded = Store(program.Path).Load();

        Assert.Equal(0, loaded["X"].Min);
        Assert.Equal(1, loaded["X"].Max);
        if (loaded.Count == 2)
        {
            Assert.Equal(2, loaded["Y"].Min);
            Assert.Equal(3, loaded["Y"].Max);
        }
    }

    [Fact]
    public void Utf8_bom_still_loads()
    {
        using var program = new TempProgram();
        var path = TravelPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var body = Encoding.UTF8.GetBytes("""{ "Z": { "Min": 3, "Max": 9 } }""");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. body]);

        var axis = Store(program.Path).Load()["Z"];
        Assert.Equal(3, axis.Min);
        Assert.Equal(9, axis.Max);
    }

    [Fact]
    public async Task Save_creates_the_file_and_round_trips()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);
        var updated = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

        var result = await store.SaveAxisAsync(
            "X",
            new AxisTravel
            {
                Min = 1.25,
                Max = 10.5,
                Source = "FindLimit",
                UpdatedAt = updated,
            });

        Assert.True(result.Success, result.Message);
        var path = TravelPath(program.Path);
        Assert.True(File.Exists(path));
        var text = File.ReadAllText(path);
        Assert.Contains("\"Min\"", text, StringComparison.Ordinal);
        Assert.Contains("\"Max\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("//", text, StringComparison.Ordinal);

        var loaded = store.Load()["X"];
        Assert.Equal(1.25, loaded.Min);
        Assert.Equal(10.5, loaded.Max);
        Assert.Equal("FindLimit", loaded.Source);
        Assert.Equal(updated, loaded.UpdatedAt);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Fact]
    public async Task Save_updates_one_axis_and_keeps_the_others()
    {
        using var program = new TempProgram();
        Write(
            program.Path,
            """
            {
              // keep
              "X": { "Min": 0, "Max": 10, "Source": "old", "Extra": 7 },
              "Y": { "Min": 1, "Max": 2 }
            }
            """);
        var store = Store(program.Path);

        var result = await store.SaveAxisAsync("X", new AxisTravel { Min = 3, Max = 8, Source = "FindLimit" });

        Assert.True(result.Success, result.Message);
        var loaded = store.Load();
        Assert.Equal(2, loaded.Count);
        Assert.Equal(3, loaded["X"].Min);
        Assert.Equal(8, loaded["X"].Max);
        Assert.Equal("FindLimit", loaded["X"].Source);
        Assert.Equal(1, loaded["Y"].Min);
        Assert.Equal(2, loaded["Y"].Max);
    }

    [Fact]
    public async Task Save_matches_an_existing_axis_name_without_changing_its_file_key()
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "XAxis": { "Min": 0, "Max": 1 } }""");
        var store = Store(program.Path);

        var result = await store.SaveAxisAsync("xaxis", new AxisTravel { Min = 4, Max = 6 });

        Assert.True(result.Success, result.Message);
        using var document = JsonDocument.Parse(File.ReadAllText(TravelPath(program.Path)));
        Assert.True(document.RootElement.TryGetProperty("XAxis", out var axis));
        Assert.Equal(4, axis.GetProperty("Min").GetDouble());
        Assert.False(document.RootElement.TryGetProperty("xaxis", out _));
        Assert.Single(store.Load());
    }

    [Fact]
    public async Task Equal_bounds_are_accepted()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);

        var result = await store.SaveAxisAsync("X", new AxisTravel { Min = 5, Max = 5 });

        Assert.True(result.Success, result.Message);
        var loaded = store.Load()["X"];
        Assert.Equal(5, loaded.Min);
        Assert.Equal(5, loaded.Max);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Empty_axis_name_fails_and_does_not_write(string? axisName)
    {
        using var program = new TempProgram();
        var store = Store(program.Path);

        var result = await store.SaveAxisAsync(axisName!, new AxisTravel { Min = 0, Max = 1 });

        Assert.False(result.Success);
        Assert.Contains("轴名", result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(TravelPath(program.Path)));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(double.NaN, 1)]
    [InlineData(0, double.NaN)]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(0, double.NegativeInfinity)]
    [InlineData(double.NegativeInfinity, double.PositiveInfinity)]
    public async Task Invalid_bounds_fail_and_leave_the_file(double min, double max)
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "Y": { "Min": 0, "Max": 1 } }""");
        var original = File.ReadAllText(TravelPath(program.Path));
        var store = Store(program.Path);

        var result = await store.SaveAxisAsync("X", new AxisTravel { Min = min, Max = max });

        Assert.False(result.Success);
        Assert.Equal(original, File.ReadAllText(TravelPath(program.Path)));
        Assert.False(store.Load().ContainsKey("X"));
    }

    [Fact]
    public async Task Save_null_travel_throws()
    {
        using var program = new TempProgram();
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Store(program.Path).SaveAxisAsync("X", null!));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("123")]
    [InlineData("""{ "X": { "Min": 0 } }""")]
    [InlineData("""{ "X": { "Max": 1 } }""")]
    [InlineData("""{ "X": { "Min": 2, "Max": 1 } }""")]
    [InlineData("""{ "X": { "Min": "0", "Max": 1 } }""")]
    [InlineData("""{ "X": { "Min": null, "Max": 1 } }""")]
    [InlineData("""{ "X": 1 }""")]
    [InlineData("""{ "": { "Min": 0, "Max": 1 } }""")]
    [InlineData("""{ " ": { "Min": 0, "Max": 1 } }""")]
    [InlineData("""{ "X": { "Min": 0, "Max": 1 }, "x": { "Min": 2, "Max": 3 } }""")]
    [InlineData("""{ "X": { "Min": 0, "min": 1, "Max": 2 } }""")]
    [InlineData("""{ "X": { "Min": 0, "Max": 1, "Source": 4 } }""")]
    [InlineData("""{ "X": { "Min": 0, "Max": 1, "UpdatedAt": "not-a-time" } }""")]
    public void Corrupt_file_throws_and_leaves_the_original(string json)
    {
        using var program = new TempProgram();
        var path = TravelPath(program.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var original = Encoding.UTF8.GetBytes(json);
        File.WriteAllBytes(path, original);

        var error = Assert.Throws<InvalidDataException>(() => Store(program.Path).Load());

        Assert.Contains("AxisTravel.json", error.Message, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".corrupt"));
    }

    [Fact]
    public void Duplicate_axis_keys_throw()
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "X": { "Min": 0, "Max": 1 }, "X": { "Min": 2, "Max": 3 } }""");

        var error = Assert.Throws<InvalidDataException>(() => Store(program.Path).Load());
        Assert.Contains("重复", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_on_a_corrupt_file_throws_and_does_not_overwrite()
    {
        using var program = new TempProgram();
        Write(program.Path, "{");
        var original = File.ReadAllText(TravelPath(program.Path));

        await Assert.ThrowsAsync<InvalidDataException>(
            () => Store(program.Path).SaveAxisAsync("X", new AxisTravel { Min = 0, Max = 1 }));

        Assert.Equal(original, File.ReadAllText(TravelPath(program.Path)));
    }

    [Fact]
    public void Directory_at_the_travel_path_throws()
    {
        using var program = new TempProgram();
        Directory.CreateDirectory(TravelPath(program.Path));

        Assert.Throws<IOException>(() => Store(program.Path).Load());
    }

    [Fact]
    public void Unreadable_file_throws()
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "X": { "Min": 0, "Max": 1 } }""");
        var path = TravelPath(program.Path);
        if (OperatingSystem.IsWindows())
        {
            using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.ThrowsAny<Exception>(() => Store(program.Path).Load());
            return;
        }

        Assert.True(TryDenyRead(path), "无法去掉 AxisTravel.json 的读权限。");
        try
        {
            Assert.ThrowsAny<Exception>(() => Store(program.Path).Load());
        }
        finally
        {
            RestoreRead(path);
        }
    }

    [Fact]
    public async Task Concurrent_saves_of_different_axes_all_persist()
    {
        using var program = new TempProgram();
        var store = Store(program.Path);
        const int count = 24;

        var tasks = Enumerable.Range(0, count)
            .Select(index => store.SaveAxisAsync(
                "A" + index,
                new AxisTravel { Min = index, Max = index + 1 }))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.True(result.Success, result.Message));
        var loaded = store.Load();
        Assert.Equal(count, loaded.Count);
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(index, loaded["A" + index].Min);
            Assert.Equal(index + 1, loaded["A" + index].Max);
        }

        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(TravelPath(program.Path))!, "*.tmp"));
    }

    [Fact]
    public async Task Concurrent_loads_during_save_see_complete_json()
    {
        using var program = new TempProgram();
        Write(program.Path, """{ "X": { "Min": 0, "Max": 1 } }""");
        var store = Store(program.Path);
        using var started = new ManualResetEventSlim(false);
        var failures = 0;

        var readers = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            started.Wait();
            for (var i = 0; i < 40; i++)
            {
                try
                {
                    var loaded = store.Load();
                    if (!loaded.ContainsKey("X"))
                    {
                        Interlocked.Increment(ref failures);
                    }
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failures);
                }
            }
        })).ToArray();

        started.Set();
        for (var i = 0; i < 20; i++)
        {
            var saved = await store.SaveAxisAsync("X", new AxisTravel { Min = i, Max = i + 5 });
            Assert.True(saved.Success, saved.Message);
        }

        await Task.WhenAll(readers);
        Assert.Equal(0, failures);
        var final = store.Load()["X"];
        Assert.Equal(19, final.Min);
        Assert.Equal(24, final.Max);
    }

    [Fact]
    public async Task Cancelled_save_does_not_create_a_file()
    {
        using var program = new TempProgram();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Store(program.Path).SaveAxisAsync(
                "X",
                new AxisTravel { Min = 0, Max = 1 },
                cancelled.Token));

        Assert.False(File.Exists(TravelPath(program.Path)));
    }

    private static AxisTravelStore Store(string programDirectory) => new(programDirectory);

    private static string TravelPath(string programDirectory) =>
        AppPaths.Combine(programDirectory, AppPaths.AxisTravelFile);

    private static void Write(string programDirectory, string json)
    {
        var path = TravelPath(programDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    private static bool TryDenyRead(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return false;
            }

            File.SetUnixFileMode(path, UnixFileMode.None);
            try
            {
                _ = File.ReadAllText(path);
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            catch (IOException)
            {
                return true;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void RestoreRead(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                return;
            }

            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception)
        {
        }
    }

    private sealed class TempProgram : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("agingtool-travel-");

        public string Path => _directory.FullName;

        public void Dispose()
        {
            try
            {
                RestoreTree(_directory.FullName);
                _directory.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void RestoreTree(string root)
        {
            if (!Directory.Exists(root))
            {
                return;
            }

            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                RestoreRead(file);
            }
        }
    }
}
