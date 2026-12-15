using System.Reflection;
using AgingTool.Shared.Infrastructure;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace AgingTool.Tests.Unit;

public class AppLogTests
{
    [Fact]
    public void Configure_creates_a_daily_file_under_data_logs()
    {
        var program = Directory.CreateTempSubdirectory("agingtool-log-");
        var previous = Log.Logger;
        try
        {
            AppLog.Configure(program.FullName);
            AppLog.Close();

            var logs = AppPaths.Combine(program.FullName, AppPaths.LogsDirectory);
            var file = Assert.Single(Directory.GetFiles(logs));
            Assert.Matches(@"^agingtool-\d{8}\.log$", Path.GetFileName(file));
            Assert.Contains("应用程序日志已启动。", File.ReadAllText(file));
        }
        finally
        {
            Log.Logger = previous;
            program.Delete(recursive: true);
        }
    }

    [Fact]
    public void Logger_keeps_information_and_drops_debug_and_framework_information()
    {
        var program = Directory.CreateTempSubdirectory("agingtool-log-");
        try
        {
            var logs = AppPaths.Combine(program.FullName, AppPaths.LogsDirectory);
            using (var logger = AppLog.CreateLogger(program.FullName))
            {
                logger.Debug("调试不应落盘");
                logger.Information("应用信息应落盘");
                logger.ForContext(Constants.SourceContextPropertyName, "Microsoft.Extensions.Hosting.Host")
                    .Information("微软信息不应落盘");
                logger.ForContext(Constants.SourceContextPropertyName, "Microsoft.Extensions.Hosting.Host")
                    .Warning("微软警告应落盘");
                logger.ForContext(Constants.SourceContextPropertyName, "System.Net.Http.HttpClient")
                    .Information("系统信息不应落盘");
                logger.ForContext(Constants.SourceContextPropertyName, "System.Net.Http.HttpClient")
                    .Warning("系统警告应落盘");
            }

            var text = File.ReadAllText(Assert.Single(Directory.GetFiles(logs)));
            Assert.Contains("应用信息应落盘", text);
            Assert.Contains("微软警告应落盘", text);
            Assert.Contains("系统警告应落盘", text);
            Assert.DoesNotContain("调试不应落盘", text);
            Assert.DoesNotContain("微软信息不应落盘", text);
            Assert.DoesNotContain("系统信息不应落盘", text);
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    [Fact]
    public void File_sink_rolls_each_day_at_50mb_and_keeps_30_files()
    {
        Assert.Equal(LogEventLevel.Information, AppLog.MinimumLevel);
        Assert.Equal(LogEventLevel.Warning, AppLog.FrameworkMinimumLevel);
        Assert.Equal("Microsoft", AppLog.MicrosoftSource);
        Assert.Equal("System", AppLog.SystemSource);
        Assert.Equal(50L * 1024 * 1024, AppLog.FileSizeLimitBytes);
        Assert.Equal(30, AppLog.RetainedFileCountLimit);
        Assert.Equal(RollingInterval.Day, AppLog.RollInterval);

        var program = Directory.CreateTempSubdirectory("agingtool-log-");
        try
        {
            var logs = AppPaths.Combine(program.FullName, AppPaths.LogsDirectory);
            using (var logger = AppLog.CreateLogger(program.FullName))
            {
                var sink = FindSink(logger, "RollingFileSink");
                Assert.Equal(AppLog.FileSizeLimitBytes, RequireField(sink, "_fileSizeLimitBytes"));
                Assert.Equal(AppLog.RetainedFileCountLimit, RequireField(sink, "_retainedFileCountLimit"));
                Assert.Equal(true, RequireField(sink, "_rollOnFileSizeLimit"));

                var roller = RequireField(sink, "_roller");
                Assert.Equal(RollingInterval.Day, RequireField(roller, "_interval"));
                Assert.Equal(logs, (string)RequireField(roller, "_directory"));

                for (var i = 0; i < 40; i++)
                {
                    var day = new DateTime(2000, 1, 1).AddDays(i);
                    File.WriteAllText(Path.Combine(logs, $"agingtool-{day:yyyyMMdd}.log"), "old");
                }

                logger.Information("保留策略检查");
            }

            var files = Directory.GetFiles(logs);
            Assert.Equal(30, files.Length);
            Assert.Contains(files, file => Path.GetFileName(file) == $"agingtool-{DateTime.Now:yyyyMMdd}.log");
            Assert.False(File.Exists(Path.Combine(logs, "agingtool-20000101.log")));
            Assert.False(File.Exists(Path.Combine(logs, "agingtool-20000111.log")));
            Assert.True(File.Exists(Path.Combine(logs, "agingtool-20000112.log")));
            Assert.True(File.Exists(Path.Combine(logs, "agingtool-20000209.log")));
        }
        finally
        {
            program.Delete(recursive: true);
        }
    }

    [Fact]
    public void Logging_assembly_does_not_reference_hosting_integration()
    {
        var referenced = typeof(AppLog).Assembly
            .GetReferencedAssemblies()
            .Select(assembly => assembly.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("Serilog", referenced);
        Assert.Contains("Serilog.Sinks.File", referenced);
        Assert.DoesNotContain("Microsoft.Extensions.Hosting", referenced);
        Assert.DoesNotContain("Serilog.Extensions.Hosting", referenced);
        Assert.DoesNotContain("Serilog.Extensions.Logging", referenced);
        Assert.DoesNotContain("CommunityToolkit.Mvvm", referenced);
    }

    private static object FindSink(object root, string typeName)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        var seenTypes = new List<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            var type = current.GetType();
            seenTypes.Add(type.FullName ?? type.Name);
            if (type.Name == typeName)
            {
                return current;
            }

            if (type.Namespace is null || !type.Namespace.StartsWith("Serilog", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Push(stack, field.GetValue(current));
            }
        }

        throw new Xunit.Sdk.XunitException(
            $"Did not find {typeName}. Saw: {string.Join(", ", seenTypes.Distinct())}");
    }

    private static void Push(Stack<object> stack, object? value)
    {
        switch (value)
        {
            case null:
            case string:
            case ValueType:
                return;
            case System.Collections.IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    Push(stack, item);
                }

                return;
            default:
                stack.Push(value);
                return;
        }
    }

    private static object RequireField(object instance, string fieldName)
    {
        var field = instance.GetType().GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var value = field!.GetValue(instance);
        Assert.NotNull(value);
        return value!;
    }
}
