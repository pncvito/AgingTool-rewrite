using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Report;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Report;

/// <summary>
/// 线体工站和按结束日生成的 Excel 日报表。
/// 跨天运行计入结束日。目标文件被占用时抛出 <see cref="IOException"/>，不另存副本。
/// </summary>
public sealed class BurnInReportService : IBurnInReportService
{
    private readonly string _programDirectory;
    private readonly IHistoryService _history;
    private readonly Func<AgingEngineState> _readEngineState;
    private readonly TimeProvider _time;
    private readonly ReportSettingsStore _settings;
    private readonly SemaphoreSlim _settingsGate = new(1, 1);
    private readonly SemaphoreSlim _generateGate = new(1, 1);
    private readonly int _accuracyRowLimit;
    private string _lineStation;

    internal BurnInReportService(
        string programDirectory,
        IHistoryService history,
        Func<AgingEngineState> readEngineState,
        TimeProvider time,
        int? accuracyRowLimit = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(readEngineState);
        ArgumentNullException.ThrowIfNull(time);
        _programDirectory = Path.GetFullPath(programDirectory);
        _history = history;
        _readEngineState = readEngineState;
        _time = time;
        _settings = new ReportSettingsStore(_programDirectory);
        _accuracyRowLimit = accuracyRowLimit ?? AgingLimits.ReportAccuracyRowLimit;
        _lineStation = _settings.Load();
    }

    public string LineStation => _lineStation;

    public async Task<OperationResult> SaveLineStationAsync(
        string lineStation,
        CancellationToken cancellationToken = default)
    {
        var value = lineStation ?? "";
        await _settingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsAgingBusy(out var busy))
            {
                return OperationResult.Fail(busy);
            }

            try
            {
                await _settings.SaveAsync(value, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return OperationResult.Fail("保存线体工站失败：" + ex.Message);
            }

            _lineStation = value;
            return OperationResult.Ok();
        }
        finally
        {
            _settingsGate.Release();
        }
    }

    public async Task GenerateAsync(DateOnly day, CancellationToken cancellationToken = default)
    {
        await _generateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Run(() => Generate(day, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _generateGate.Release();
        }
    }

    public async Task<OperationResult> ExportHistoryCsvAsync(
        HistoryQuery query,
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var sessions = _history.Query(query);
            await HistoryCsvExporter.WriteAsync(filePath, sessions, cancellationToken).ConfigureAwait(false);
            return OperationResult.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail("导出历史 CSV 失败：" + ex.Message);
        }
    }

    private void Generate(DateOnly day, CancellationToken cancellationToken)
    {
        var templatePath = AppPaths.Combine(_programDirectory, AppPaths.ReportTemplateFile);
        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException("找不到报表模板 BurnInReportTemplate.xlsx。", templatePath);
        }

        var destination = AppPaths.Combine(_programDirectory, AppPaths.DailyReportFile(day));
        EnsureNotLocked(destination);

        var sessions = SessionsEndingOn(day);
        if (sessions.Count == 0)
        {
            throw new InvalidOperationException(EmptyDayMessage(day));
        }

        var accuracy = CollectAccuracy(sessions);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        var tempPath = Path.Combine(
            Path.GetDirectoryName(destination)!,
            "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp.xlsx");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReportWorkbook.Write(templatePath, tempPath, _lineStation, sessions, accuracy, _time.LocalTimeZone);
            if (accuracy.Count > 1)
            {
                AccuracySheetStreamer.AppendRows(tempPath, accuracy.Skip(1).ToArray());
            }
            else
            {
                AccuracySheetStreamer.UpdateDimension(tempPath, Math.Max(1, accuracy.Count + 1));
            }

            EnsureNotLocked(destination);
            File.Move(tempPath, destination, overwrite: true);
        }
        catch (IOException)
        {
            TryDelete(tempPath);
            throw;
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private List<AgingSessionRecord> SessionsEndingOn(DateOnly day)
    {
        return _history.Query(new HistoryQuery())
            .Where(session => session.EndTime is { } end && LocalDay(end) == day && KeepRun(session))
            .OrderBy(session => session.StartTime)
            .ThenBy(session => session.EndTime)
            .ThenBy(session => session.Id, StringComparer.Ordinal)
            .ToList();
    }

    internal static bool KeepRun(AgingSessionRecord session)
    {
        if (session.EndTime is not { } end)
        {
            return false;
        }

        if (session.FinalState is StoredFinalState.Failed or StoredFinalState.Interrupted)
        {
            return true;
        }

        return !(session.CompletedCycles == 0 && (end - session.StartTime).TotalHours < 0.001);
    }

    private string EmptyDayMessage(DateOnly day)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _time.LocalTimeZone).DateTime);
        var prefix = day == today ? "当天" : $"{day:yyyy-MM-dd} ";
        return prefix + "没有已结束的老化运行记录，无法生成报表";
    }

    private List<AccuracySheetRow> CollectAccuracy(IReadOnlyList<AgingSessionRecord> sessions)
    {
        var rows = new List<(DateTime Time, int Cycle, AgingSessionRecord Run, AccuracyRecord Record)>();
        foreach (var session in sessions)
        {
            var records = _history.GetAccuracy(session.Id) ?? session.AccuracyRecords;
            foreach (var record in records)
            {
                rows.Add((record.Time, record.Cycle, session, record));
            }
        }

        var ordered = rows
            .OrderBy(item => item.Time)
            .ThenBy(item => item.Cycle)
            .ToList();
        if (ordered.Count > _accuracyRowLimit)
        {
            ordered = ordered.Skip(ordered.Count - _accuracyRowLimit).ToList();
        }

        return ordered
            .Select((item, index) => ReportWorkbook.ToRow(index + 1, item.Run, item.Record))
            .ToList();
    }

    private DateOnly LocalDay(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, _time.LocalTimeZone).DateTime);

    private bool IsAgingBusy(out string message)
    {
        AgingEngineState state;
        try
        {
            state = _readEngineState();
        }
        catch (NotImplementedException)
        {
            message = "";
            return false;
        }

        if (state is AgingEngineState.Prechecking
            or AgingEngineState.Running
            or AgingEngineState.Paused
            or AgingEngineState.Stopping)
        {
            message = state switch
            {
                AgingEngineState.Prechecking => "老化预检中，不能修改线体工站。",
                AgingEngineState.Running => "老化运行中，不能修改线体工站。",
                AgingEngineState.Paused => "老化已暂停，不能修改线体工站。",
                AgingEngineState.Stopping => "老化停止中，不能修改线体工站。",
                _ => "老化进行中，不能修改线体工站。",
            };
            return true;
        }

        message = "";
        return false;
    }

    internal static void EnsureNotLocked(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("日报表文件正在使用，请关闭后重试。", ex);
        }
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
