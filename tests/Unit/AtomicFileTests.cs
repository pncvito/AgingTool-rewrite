using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class AtomicFileTests
{
    [Fact]
    public void Replace_policy_is_ten_attempts_with_one_hundred_milliseconds_between_them()
    {
        Assert.Equal(10, AtomicFile.ReplaceRetryCount);
        Assert.Equal(TimeSpan.FromMilliseconds(100), AtomicFile.ReplaceRetryDelay);
    }

    [Fact]
    public async Task Write_creates_the_directory_replaces_the_file_and_leaves_no_temp_file()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-atomic-");
        try
        {
            var destination = Path.Combine(root.FullName, "Data", "Auth", "accounts.json");

            await AtomicFile.WriteAllTextAsync(destination, "first");
            Assert.Equal("first", await File.ReadAllTextAsync(destination));

            await AtomicFile.WriteAllBytesAsync(destination, "second"u8.ToArray());
            Assert.Equal("second", await File.ReadAllTextAsync(destination));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(destination)!, "*.tmp"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Write_retries_a_failed_replace_then_publishes_the_new_contents()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-atomic-");
        try
        {
            var destination = Path.Combine(root.FullName, "Data", "settings.json");
            await AtomicFile.WriteAllTextAsync(destination, "old");
            var attempts = 0;
            var delays = new List<TimeSpan>();
            var behavior = new AtomicFileBehavior
            {
                ReplaceAsync = (tempPath, destinationPath, _) =>
                {
                    attempts++;
                    if (attempts < 3)
                    {
                        throw new IOException("busy");
                    }

                    File.Move(tempPath, destinationPath, overwrite: true);
                    return Task.CompletedTask;
                },
                DelayAsync = (delay, _) =>
                {
                    delays.Add(delay);
                    return Task.CompletedTask;
                },
            };

            await AtomicFile.WriteAllBytesAsync(destination, "new"u8.ToArray(), CancellationToken.None, behavior);

            Assert.Equal(3, attempts);
            Assert.Equal([AtomicFile.ReplaceRetryDelay, AtomicFile.ReplaceRetryDelay], delays);
            Assert.Equal("new", await File.ReadAllTextAsync(destination));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(destination)!, "*.tmp"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Write_gives_up_after_ten_replace_failures_and_keeps_the_previous_file()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-atomic-");
        try
        {
            var destination = Path.Combine(root.FullName, "Data", "settings.json");
            await AtomicFile.WriteAllTextAsync(destination, "old");
            var attempts = 0;
            var delays = 0;
            var behavior = new AtomicFileBehavior
            {
                ReplaceAsync = (_, _, _) =>
                {
                    attempts++;
                    throw new IOException("busy");
                },
                DelayAsync = (_, _) =>
                {
                    delays++;
                    return Task.CompletedTask;
                },
            };

            var exception = await Assert.ThrowsAsync<IOException>(() =>
                AtomicFile.WriteAllBytesAsync(destination, "new"u8.ToArray(), CancellationToken.None, behavior));

            Assert.Equal("busy", exception.Message);
            Assert.Equal(AtomicFile.ReplaceRetryCount, attempts);
            Assert.Equal(AtomicFile.ReplaceRetryCount - 1, delays);
            Assert.Equal("old", await File.ReadAllTextAsync(destination));
            Assert.Empty(Directory.GetFiles(root.FullName, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Write_when_cancelled_does_not_create_the_destination()
    {
        var root = Directory.CreateTempSubdirectory("agingtool-atomic-");
        try
        {
            var destination = Path.Combine(root.FullName, "Data", "settings.json");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                AtomicFile.WriteAllBytesAsync(destination, "new"u8.ToArray(), cancellation.Token));

            Assert.False(File.Exists(destination));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
