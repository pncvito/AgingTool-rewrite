using System.Globalization;
using System.Text.Json;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.History;

/// <summary>
/// 日历史 upsert、精度明细分离、365 天清理和启动中断补记。
/// 日文件和精度文件都是 JSON 数组。枚举在这两个文件里写成文本。
/// </summary>
public sealed class HistoryService : IHistoryService
{
    private readonly string _programDirectory;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public HistoryService()
        : this(AppContext.BaseDirectory, TimeProvider.System)
    {
    }

    internal HistoryService(string programDirectory, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        ArgumentNullException.ThrowIfNull(time);
        _programDirectory = Path.GetFullPath(programDirectory);
        _time = time;
    }

    public async Task RecordSessionAsync(AgingSessionRecord session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        RequireRunId(session.Id);

        var stored = ForDayFile(session);
        var accuracy = session.AccuracyRecords.ToList();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await UpsertUnlockedAsync(stored, accuracy, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<AgingSessionRecord> Query(HistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _gate.Wait();
        try
        {
            return QueryUnlocked(query);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<AgingSessionRecord>> QueryAsync(
        HistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => QueryUnlocked(query), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<AccuracyRecord>? GetAccuracy(string runId)
    {
        var path = AccuracyPath(runId);
        _gate.Wait();
        try
        {
            if (File.Exists(path))
            {
                return ReadAccuracyUnlocked(path);
            }

            var embedded = FindEmbeddedAccuracy(runId);
            return embedded is { Count: > 0 } ? embedded : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public int DeleteExpiredAccuracy()
    {
        _gate.Wait();
        try
        {
            return DeleteExpiredAccuracyUnlocked();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<AgingSessionRecord>> RecoverInterruptedAsync(
        EndDayReportRefresh? refreshEndDayReport = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        List<AgingSessionRecord> recovered;
        List<DateOnly> endDays;
        try
        {
            (recovered, endDays) = await RecoverUnlockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (refreshEndDayReport is not null)
        {
            foreach (var day in endDays)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await refreshEndDayReport(day, cancellationToken).ConfigureAwait(false);
            }
        }

        return recovered;
    }

    private async Task UpsertUnlockedAsync(
        AgingSessionRecord stored,
        List<AccuracyRecord> accuracy,
        CancellationToken cancellationToken)
    {
        var day = LocalDay(stored.StartTime);
        var path = DayPath(day);
        var loaded = LoadDay(path);
        if (loaded.Corrupt)
        {
            Quarantine(path);
        }

        var records = loaded.Corrupt ? [] : loaded.Records;
        if (accuracy.Count == 0 && !File.Exists(AccuracyPath(stored.Id)))
        {
            var embedded = FindEmbeddedAccuracy(stored.Id);
            if (embedded is { Count: > 0 })
            {
                stored.AccuracyRecords = embedded.ToList();
            }
        }

        await SpillEmbeddedAccuracyAsync(records, stored.Id, cancellationToken).ConfigureAwait(false);
        var alreadyThere = records.Exists(record => record.Id == stored.Id);
        records = Merge(records, stored);
        await WriteDayAsync(day, records, cancellationToken).ConfigureAwait(false);

        if (!alreadyThere)
        {
            await RemoveFromOtherDaysAsync(stored.Id, day, cancellationToken).ConfigureAwait(false);
        }

        if (accuracy.Count > 0)
        {
            await WriteAccuracyAsync(stored.Id, accuracy, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<(List<AgingSessionRecord> Recovered, List<DateOnly> EndDays)> RecoverUnlockedAsync(
        CancellationToken cancellationToken)
    {
        var now = Now();
        var earliest = LookbackStart(now);
        var recovered = new List<AgingSessionRecord>();
        var endDays = new List<DateOnly>();

        foreach (var day in ListDays())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (day < LocalDay(earliest) || day > LocalDay(now))
            {
                continue;
            }

            var loaded = LoadDay(DayPath(day));
            if (loaded.Corrupt)
            {
                continue;
            }

            foreach (var session in loaded.Records)
            {
                if (session.EndTime is not null || session.StartTime < earliest || !IsSafeRunId(session.Id))
                {
                    continue;
                }

                session.EndTime = EstimateEnd(session, now);
                session.FinalState = StoredFinalState.Interrupted;
                session.IsSuccess = false;
                if (string.IsNullOrWhiteSpace(session.FailureReason))
                {
                    session.FailureReason = StoredFinalState.InterruptedReason;
                }

                var accuracy = session.AccuracyRecords.ToList();
                var stored = ForDayFile(session);
                await UpsertUnlockedAsync(stored, accuracy, cancellationToken).ConfigureAwait(false);

                recovered.Add(stored);
                var endDay = LocalDay(stored.EndTime!.Value);
                if (!endDays.Contains(endDay))
                {
                    endDays.Add(endDay);
                }
            }
        }

        endDays.Sort();
        return (recovered, endDays);
    }

    private IReadOnlyList<AgingSessionRecord> QueryUnlocked(HistoryQuery query)
    {
        var byId = new Dictionary<string, AgingSessionRecord>(StringComparer.Ordinal);
        var anonymous = new List<AgingSessionRecord>();
        foreach (var day in ListDays())
        {
            if (query.From is { } from && day < from)
            {
                continue;
            }

            if (query.To is { } to && day > to)
            {
                continue;
            }

            var loaded = LoadDay(DayPath(day));
            if (loaded.Corrupt)
            {
                continue;
            }

            foreach (var record in loaded.Records)
            {
                if (string.IsNullOrEmpty(record.Id))
                {
                    anonymous.Add(record);
                    continue;
                }

                byId[record.Id] = record;
            }
        }

        IEnumerable<AgingSessionRecord> rows = byId.Values.Concat(anonymous);
        if (!string.IsNullOrWhiteSpace(query.OperatorName))
        {
            var name = query.OperatorName.Trim();
            rows = rows.Where(record => record.Operator?.Contains(name, StringComparison.OrdinalIgnoreCase) == true);
        }

        return rows
            .OrderByDescending(record => record.StartTime)
            .ThenByDescending(record => record.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private int DeleteExpiredAccuracyUnlocked()
    {
        var directory = AccuracyDirectoryPath();
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        var cutoff = (_time.GetUtcNow() - AgingLimits.AccuracyRetention).UtcDateTime;
        var deleted = 0;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
        {
            DateTime written;
            try
            {
                written = File.GetLastWriteTimeUtc(path);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            if (written >= cutoff)
            {
                continue;
            }

            try
            {
                File.Delete(path);
                deleted++;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return deleted;
    }

    private async Task RemoveFromOtherDaysAsync(string id, DateOnly keepDay, CancellationToken cancellationToken)
    {
        foreach (var day in ListDays())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (day == keepDay)
            {
                continue;
            }

            var loaded = LoadDay(DayPath(day));
            if (loaded.Corrupt)
            {
                continue;
            }

            if (loaded.Records.RemoveAll(record => record.Id == id) > 0)
            {
                await WriteDayAsync(day, loaded.Records, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private readonly record struct DayLoad(List<AgingSessionRecord> Records, bool Corrupt);

    private static DayLoad LoadDay(string path)
    {
        if (!File.Exists(path))
        {
            return new([], false);
        }

        try
        {
            var records = JsonSerializer.Deserialize<List<AgingSessionRecord?>>(File.ReadAllText(path), HistoryJson.Options);
            if (records is null)
            {
                return new([], true);
            }

            return new(records.Where(record => record is not null).Select(record => record!).ToList(), false);
        }
        catch (JsonException)
        {
            return new([], true);
        }
    }

    private IReadOnlyList<AccuracyRecord>? ReadAccuracyUnlocked(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var records = JsonSerializer.Deserialize<List<AccuracyRecord>>(File.ReadAllText(path), HistoryJson.Options);
            if (records is null)
            {
                Quarantine(path);
                return null;
            }

            return records;
        }
        catch (JsonException)
        {
            Quarantine(path);
            return null;
        }
    }

    private async Task WriteDayAsync(
        DateOnly day,
        List<AgingSessionRecord> records,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(records, HistoryJson.Options);
        await AtomicFile.WriteAllTextAsync(DayPath(day), json, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteAccuracyAsync(
        string runId,
        IReadOnlyList<AccuracyRecord> records,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(records, HistoryJson.Options);
        await AtomicFile.WriteAllTextAsync(AccuracyPath(runId), json, cancellationToken).ConfigureAwait(false);
    }

    private IEnumerable<DateOnly> ListDays()
    {
        var directory = HistoryDirectoryPath();
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var days = new List<DateOnly>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (TryParseDay(path, out var day))
            {
                days.Add(day);
            }
        }

        days.Sort();
        return days;
    }

    private string HistoryDirectoryPath() => AppPaths.Combine(_programDirectory, AppPaths.HistoryDirectory);

    private string AccuracyDirectoryPath() => AppPaths.Combine(_programDirectory, AppPaths.AccuracyDirectory);

    private string DayPath(DateOnly day) => AppPaths.Combine(_programDirectory, AppPaths.HistoryFile(day));

    private string AccuracyPath(string runId) => AppPaths.Combine(_programDirectory, AppPaths.AccuracyFile(runId));

    private DateTimeOffset Now() => TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _time.LocalTimeZone);

    /// <summary>本地今天零点再往前 30 天，不是从现在倒推 30×24 小时。</summary>
    private DateTimeOffset LookbackStart(DateTimeOffset now)
    {
        var startDay = LocalDay(now).AddDays(-AgingLimits.InterruptedLookback.Days);
        var midnight = DateTime.SpecifyKind(startDay.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, _time.LocalTimeZone.GetUtcOffset(midnight));
    }

    private DateTimeOffset EstimateEnd(AgingSessionRecord session, DateTimeOffset now)
    {
        DateTimeOffset latest;
        try
        {
            latest = session.StartTime + CycleDuration(session);
        }
        catch (OverflowException)
        {
            latest = now;
        }

        foreach (var item in session.Events)
        {
            var time = ToLocalOffset(item.Time);
            if (time > latest)
            {
                latest = time;
            }
        }

        foreach (var fault in session.Faults)
        {
            var time = ToLocalOffset(fault.Timestamp);
            if (time > latest)
            {
                latest = time;
            }
        }

        return latest > now ? now : latest;
    }

    private static TimeSpan CycleDuration(AgingSessionRecord session)
    {
        var seconds = session.CompletedCycles * session.Stats.AvgCycleSeconds;
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0)
        {
            return TimeSpan.Zero;
        }

        try
        {
            return TimeSpan.FromSeconds(seconds);
        }
        catch (OverflowException)
        {
            return TimeSpan.MaxValue;
        }
        catch (ArgumentOutOfRangeException)
        {
            return TimeSpan.MaxValue;
        }
    }

    private DateTimeOffset ToLocalOffset(DateTime time)
    {
        if (time.Kind == DateTimeKind.Utc)
        {
            return new DateTimeOffset(time, TimeSpan.Zero);
        }

        var unspecified = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, _time.LocalTimeZone.GetUtcOffset(unspecified));
    }

    private IReadOnlyList<AccuracyRecord>? FindEmbeddedAccuracy(string runId)
    {
        AgingSessionRecord? best = null;
        foreach (var day in ListDays())
        {
            var loaded = LoadDay(DayPath(day));
            if (loaded.Corrupt)
            {
                continue;
            }

            foreach (var record in loaded.Records)
            {
                if (record.Id != runId || record.AccuracyRecords.Count == 0)
                {
                    continue;
                }

                if (best is null || record.StartTime >= best.StartTime)
                {
                    best = record;
                }
            }
        }

        return best?.AccuracyRecords;
    }

    private async Task SpillEmbeddedAccuracyAsync(
        List<AgingSessionRecord> records,
        string skipId,
        CancellationToken cancellationToken)
    {
        foreach (var record in records)
        {
            if (record.AccuracyRecords.Count == 0 || record.Id == skipId || !IsSafeRunId(record.Id))
            {
                continue;
            }

            if (!File.Exists(AccuracyPath(record.Id)))
            {
                await WriteAccuracyAsync(record.Id, record.AccuracyRecords, cancellationToken).ConfigureAwait(false);
            }

            record.AccuracyRecords = [];
        }
    }

    private DateOnly LocalDay(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, _time.LocalTimeZone).DateTime);

    private static bool TryParseDay(string path, out DateOnly day)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return DateOnly.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    private static List<AgingSessionRecord> Merge(List<AgingSessionRecord> records, AgingSessionRecord session)
    {
        var merged = new List<AgingSessionRecord>(records.Count + 1);
        var placed = false;
        foreach (var record in records)
        {
            if (record.Id == session.Id)
            {
                if (!placed)
                {
                    merged.Add(session);
                    placed = true;
                }

                continue;
            }

            merged.Add(record);
        }

        if (!placed)
        {
            merged.Add(session);
        }

        return merged;
    }

    private static AgingSessionRecord ForDayFile(AgingSessionRecord session)
    {
        return new AgingSessionRecord
        {
            Id = session.Id,
            RecipeId = session.RecipeId,
            RecipeName = session.RecipeName,
            MachineType = session.MachineType,
            Operator = session.Operator,
            StartTime = session.StartTime,
            EndTime = session.EndTime,
            TotalCycles = session.TotalCycles,
            CompletedCycles = session.CompletedCycles,
            IsSuccess = session.IsSuccess,
            FailureReason = session.FailureReason,
            Faults = session.Faults.Select(fault => new SessionFaultLog
            {
                Timestamp = fault.Timestamp,
                Code = fault.Code,
                Message = fault.Message,
            }).ToList(),
            MachineId = session.MachineId,
            MachineName = session.MachineName,
            RunMode = session.RunMode,
            DurationHours = session.DurationHours,
            FinalState = session.FinalState,
            Stats = session.Stats.Copy(),
            Events = session.Events.Select(item => new RunEvent
            {
                Time = item.Time,
                Level = item.Level,
                Message = item.Message,
            }).ToList(),
            AccuracyRecords = [],
            AccuracyTolerance = session.AccuracyTolerance,
            DryRun = session.DryRun,
            ExtensionData = session.ExtensionData is null
                ? null
                : new Dictionary<string, JsonElement>(session.ExtensionData),
        };
    }

    private static void RequireRunId(string? runId)
    {
        _ = AppPaths.AccuracyFile(runId ?? "");
    }

    private static bool IsSafeRunId(string? runId)
    {
        try
        {
            RequireRunId(runId);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private void Quarantine(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var stamp = Now().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var destination = path + "." + stamp + ".corrupt";
        var suffix = 2;
        while (File.Exists(destination))
        {
            destination = path + "." + stamp + "-" + suffix.ToString(CultureInfo.InvariantCulture) + ".corrupt";
            suffix++;
        }

        File.Move(path, destination);
    }
}
