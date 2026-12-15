using System.Text;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace AgingTool.Shared.Infrastructure;

/// <summary>
/// File log under <c>Data/Logs</c> (SPEC 6.1, SPEC 8.4, ARCH 1.3).
/// Built with <see cref="LoggerConfiguration"/> and assigned to <see cref="Log.Logger"/>.
/// There is no Generic Host or <c>Serilog.Extensions.Hosting</c> integration.
/// </summary>
public static class AppLog
{
    public const LogEventLevel MinimumLevel = LogEventLevel.Information;

    public const LogEventLevel FrameworkMinimumLevel = LogEventLevel.Warning;

    public const string MicrosoftSource = "Microsoft";

    public const string SystemSource = "System";

    /// <summary>Single file rolls after this many bytes. SPEC: 50MB.</summary>
    public const long FileSizeLimitBytes = 50L * 1024 * 1024;

    /// <summary>Daily files plus size-rolled siblings, including the current file. SPEC: 30.</summary>
    public const int RetainedFileCountLimit = 30;

    public const RollingInterval RollInterval = RollingInterval.Day;

    /// <summary>
    /// Serilog inserts the period before the extension, producing <c>agingtool-yyyyMMdd.log</c>.
    /// </summary>
    public const string LogFileName = "agingtool-.log";

    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Opens the process log under <paramref name="programDirectory"/> and writes a startup line.
    /// </summary>
    public static void Configure(string programDirectory)
    {
        var logger = CreateLogger(programDirectory);
        var previous = Log.Logger;
        Log.Logger = logger;

        if (!ReferenceEquals(previous, logger) &&
            !ReferenceEquals(previous, Logger.None) &&
            previous is IDisposable disposable)
        {
            disposable.Dispose();
        }

        Log.Information("应用程序日志已启动。");
    }

    /// <summary>
    /// Creates a file logger for <paramref name="programDirectory"/> without replacing <see cref="Log.Logger"/>.
    /// The caller owns the returned logger and must dispose it.
    /// </summary>
    public static Logger CreateLogger(string programDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);

        var logDirectory = AppPaths.Combine(programDirectory, AppPaths.LogsDirectory);
        Directory.CreateDirectory(logDirectory);

        return new LoggerConfiguration()
            .MinimumLevel.Is(MinimumLevel)
            .MinimumLevel.Override(MicrosoftSource, FrameworkMinimumLevel)
            .MinimumLevel.Override(SystemSource, FrameworkMinimumLevel)
            .WriteTo.File(
                path: Path.Combine(logDirectory, LogFileName),
                rollingInterval: RollInterval,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: FileSizeLimitBytes,
                retainedFileCountLimit: RetainedFileCountLimit,
                encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                flushToDiskInterval: FlushInterval)
            .CreateLogger();
    }

    public static void Close() => Log.CloseAndFlush();
}
