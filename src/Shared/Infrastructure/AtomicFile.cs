using System.Text;

namespace AgingTool.Shared.Infrastructure;

/// <summary>
/// Atomic replace: write a temp file in the destination directory, <c>Flush(true)</c>, then <c>Move</c> over the target.
/// A failed replace is retried <see cref="ReplaceRetryCount"/> times, waiting <see cref="ReplaceRetryDelay"/> between tries (SPEC 6.4).
/// </summary>
public static class AtomicFile
{
    public const int ReplaceRetryCount = 10;

    public static readonly TimeSpan ReplaceRetryDelay = TimeSpan.FromMilliseconds(100);

    public static Task WriteAllTextAsync(
        string destinationPath,
        string contents,
        CancellationToken cancellationToken = default) =>
        WriteAllTextAsync(destinationPath, contents, Encoding.UTF8, cancellationToken);

    public static Task WriteAllTextAsync(
        string destinationPath,
        string contents,
        Encoding encoding,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentNullException.ThrowIfNull(encoding);
        return WriteAllBytesAsync(destinationPath, encoding.GetBytes(contents), cancellationToken, behavior: null);
    }

    public static Task WriteAllBytesAsync(
        string destinationPath,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default) =>
        WriteAllBytesAsync(destinationPath, content, cancellationToken, behavior: null);

    internal static async Task WriteAllBytesAsync(
        string destinationPath,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken,
        AtomicFileBehavior? behavior)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        cancellationToken.ThrowIfCancellationRequested();

        var attempts = behavior?.MaxReplaceAttempts ?? ReplaceRetryCount;
        if (attempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(behavior), "替换次数至少为 1。");
        }

        var delay = behavior?.ReplaceRetryDelay ?? ReplaceRetryDelay;
        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);
        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            throw new ArgumentException("目标路径不是文件。", nameof(destinationPath));
        }

        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, "." + fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
        var moved = false;
        try
        {
            var fileOptions = FileOptions.Asynchronous | FileOptions.SequentialScan;
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                fileOptions))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            Exception? lastConflict = null;
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    if (behavior?.ReplaceAsync is { } replace)
                    {
                        await replace(tempPath, fullPath, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        File.Move(tempPath, fullPath, overwrite: true);
                    }

                    moved = true;
                    return;
                }
                catch (Exception ex) when (IsReplaceConflict(ex))
                {
                    lastConflict = ex;
                    if (attempt == attempts)
                    {
                        break;
                    }

                    await DelayAsync(delay, cancellationToken, behavior).ConfigureAwait(false);
                }
            }

            throw lastConflict ?? new IOException($"替换 {fullPath} 在 {attempts} 次尝试后仍失败。");
        }
        finally
        {
            if (!moved)
            {
                TryDelete(tempPath);
            }
        }
    }

    private static bool IsReplaceConflict(Exception exception) =>
        exception is IOException or UnauthorizedAccessException;

    private static Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken, AtomicFileBehavior? behavior)
    {
        if (behavior?.DelayAsync is { } delayAsync)
        {
            return delayAsync(delay, cancellationToken);
        }

        return Task.Delay(delay, cancellationToken);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class AtomicFileBehavior
{
    public int MaxReplaceAttempts { get; init; } = AtomicFile.ReplaceRetryCount;

    public TimeSpan ReplaceRetryDelay { get; init; } = AtomicFile.ReplaceRetryDelay;

    public Func<string, string, CancellationToken, Task>? ReplaceAsync { get; init; }

    public Func<TimeSpan, CancellationToken, Task>? DelayAsync { get; init; }
}
