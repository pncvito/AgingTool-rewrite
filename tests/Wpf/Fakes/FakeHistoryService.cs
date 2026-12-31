using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeHistoryService : IHistoryService
{
    public List<AgingSessionRecord> Store { get; } = [];

    public HistoryQuery? LastQuery { get; private set; }

    public bool ThrowOnQuery { get; set; }

    public TaskCompletionSource? QueryHold { get; set; }

    public TaskCompletionSource? QueryEntered { get; set; }

    public int QueryCalls { get; private set; }

    public Task RecordSessionAsync(AgingSessionRecord session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        Store.RemoveAll(item => string.Equals(item.Id, session.Id, StringComparison.Ordinal));
        Store.Add(session);
        return Task.CompletedTask;
    }

    public IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        QueryCalls++;
        LastQuery = query;
        if (ThrowOnQuery)
        {
            throw new InvalidOperationException("历史文件无法读取。");
        }

        IEnumerable<AgingSessionRecord> rows = Store;
        if (query.From is { } from)
        {
            rows = rows.Where(session => LocalDay(session.StartTime) >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(session => LocalDay(session.StartTime) <= to);
        }

        if (!string.IsNullOrWhiteSpace(query.OperatorName))
        {
            var name = query.OperatorName.Trim();
            rows = rows.Where(session =>
                session.Operator?.Contains(name, StringComparison.OrdinalIgnoreCase) == true);
        }

        return rows
            .OrderByDescending(session => session.StartTime)
            .ThenByDescending(session => session.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public async Task<IReadOnlyList<AgingSessionRecord>> QueryAsync(
        HistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        QueryEntered?.TrySetResult();
        if (QueryHold is { } hold)
        {
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Query(query);
    }

    public IReadOnlyList<AccuracyRecord>? GetAccuracy(string runId) => null;

    public int DeleteExpiredAccuracy() => 0;

    public Task<IReadOnlyList<AgingSessionRecord>> RecoverInterruptedAsync(
        EndDayReportRefresh? refreshEndDayReport = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AgingSessionRecord>>([]);

    public AgingSessionRecord Add(
        string id,
        DateTimeOffset start,
        DateTimeOffset? end,
        string operatorName,
        string? finalState = StoredFinalState.Completed,
        int completedCycles = 1,
        int totalCycles = 1)
    {
        var session = new AgingSessionRecord
        {
            Id = id,
            StartTime = start,
            EndTime = end,
            Operator = operatorName,
            FinalState = end is null ? null : finalState,
            IsSuccess = finalState is null or StoredFinalState.Completed,
            CompletedCycles = completedCycles,
            TotalCycles = totalCycles,
            RecipeName = "BurnIn",
            MachineId = "1045-001",
            MachineName = "EPIQC",
            Stats = new AgingRunStats { AlarmCount = 0, AccuracyChecks = 2, AccuracyFails = 0 },
        };
        Store.Add(session);
        return session;
    }

    private static DateOnly LocalDay(DateTimeOffset time) =>
        DateOnly.FromDateTime(time.UtcDateTime);
}
