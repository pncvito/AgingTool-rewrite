using System.IO;
using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Audit;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeOperationLog : IOperationLog
{
    public List<OperationLogEntry> Store { get; } = [];

    public List<OperationLogWrite> Recorded { get; } = [];

    public AuditQuery? LastQuery { get; private set; }

    public int QueryCalls { get; private set; }

    public AuditQuery? LastExportQuery { get; private set; }

    public string? LastExportPath { get; private set; }

    public AuditIntegrity Integrity { get; set; } = AuditIntegrity.Ok;

    public OperationResult ExportResult { get; set; } = OperationResult.Ok();

    public bool ThrowOnQuery { get; set; }

    public TaskCompletionSource? QueryHold { get; set; }

    public TaskCompletionSource? QueryEntered { get; set; }

    public TaskCompletionSource? ExportHold { get; set; }

    public TaskCompletionSource? ExportEntered { get; set; }

    public void Record(OperationLogWrite entry) => Recorded.Add(entry);

    public AuditQueryResult Query(AuditQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        QueryCalls++;
        LastQuery = query;
        if (ThrowOnQuery)
        {
            throw new InvalidOperationException("日志文件无法读取。");
        }

        return new AuditQueryResult(Filter(query), Integrity);
    }

    public async Task<AuditQueryResult> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        QueryEntered?.TrySetResult();
        if (QueryHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Query(query);
    }

    public async Task<OperationResult> ExportCsvAsync(
        AuditQuery query,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        LastExportQuery = query;
        LastExportPath = filePath;
        ExportEntered?.TrySetResult();
        if (ExportHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        if (ExportResult.Success)
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var lines = new List<string> { "时间,用户,类别,操作,详情,结果" };
            foreach (var entry in Filter(query))
            {
                lines.Add($"{entry.Time:yyyy-MM-dd HH:mm:ss},{entry.User},{entry.Category},{entry.Action},{entry.Detail},{(entry.Success ? "成功" : "失败")}");
            }

            File.WriteAllLines(filePath, lines);
        }

        return ExportResult;
    }

    public AuditIntegrity Verify(DateOnly day) => Integrity;

    public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public void Add(
        DateTimeOffset time,
        string user,
        string category,
        string action,
        string? detail,
        bool success)
    {
        Store.Add(new OperationLogEntry
        {
            Time = time,
            User = user,
            Category = category,
            Action = action,
            Detail = detail,
            Success = success,
        });
    }

    private OperationLogEntry[] Filter(AuditQuery query)
    {
        IEnumerable<OperationLogEntry> matches = Store;
        if (query.Day is { } day)
        {
            matches = matches.Where(entry => DateOnly.FromDateTime(entry.Time.DateTime) == day);
        }

        if (!string.IsNullOrWhiteSpace(query.UserName))
        {
            matches = matches.Where(entry =>
                entry.User.Contains(query.UserName.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            matches = matches.Where(entry =>
                string.Equals(entry.Category, query.Category, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            matches = matches.Where(entry =>
                Contains(entry.User, query.Keyword) ||
                Contains(entry.Category, query.Keyword) ||
                Contains(entry.Action, query.Keyword) ||
                Contains(entry.Detail, query.Keyword));
        }

        return matches
            .OrderByDescending(entry => entry.Time)
            .ToArray();
    }

    private static bool Contains(string? haystack, string needle) =>
        (haystack ?? "").Contains(needle, StringComparison.OrdinalIgnoreCase);
}
