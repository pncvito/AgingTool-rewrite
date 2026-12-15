using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AgingTool.Modules.History;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.History;
using AgingTool.Shared.Contracts.Recipe;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class HistoryServiceTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Unfinished_snapshot_past_the_snapshot_interval_is_stored_with_empty_end_time()
    {
        var (service, root, clock) = Create(Noon);
        try
        {
            var start = clock.GetUtcNow() - AgingLimits.HistorySnapshotInterval - TimeSpan.FromSeconds(1);
            Assert.True(clock.GetUtcNow() - start > AgingLimits.HistorySnapshotInterval);

            await service.RecordSessionAsync(Session("run-open", start, runMode: RunMode.Duration));

            var dayFile = File.ReadAllText(DayPath(root, DateOnly.FromDateTime(start.UtcDateTime)));
            using var document = JsonDocument.Parse(dayFile);
            var row = document.RootElement[0];
            Assert.Equal("run-open", row.GetProperty("Id").GetString());
            Assert.Equal(JsonValueKind.Null, row.GetProperty("EndTime").ValueKind);
            Assert.Equal(JsonValueKind.Null, row.GetProperty("FinalState").ValueKind);
            Assert.Equal("Duration", row.GetProperty("RunMode").GetString());

            var loaded = Assert.Single(service.Query(new HistoryQuery()));
            Assert.Null(loaded.EndTime);
            Assert.Null(loaded.FinalState);
            Assert.Equal(RunMode.Duration, loaded.RunMode);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task Startup_deletes_accuracy_files_older_than_365_days_and_keeps_day_files()
    {
        var (service, root, clock) = Create(Noon);
        try
        {
            var accuracyDir = Path.Combine(root, "Data", "History", "Accuracy");
            Directory.CreateDirectory(accuracyDir);
            var expired = Path.Combine(accuracyDir, "old-run.json");
            var kept = Path.Combine(accuracyDir, "fresh-run.json");
            var boundary = Path.Combine(accuracyDir, "boundary-run.json");
            var backup = Path.Combine(accuracyDir, "old-run.json.corrupt");
            Write(expired, "[]");
            Write(kept, "[]");
            Write(boundary, "[]");
            Write(backup, "not-json");

            var now = clock.GetUtcNow().UtcDateTime;
            File.SetLastWriteTimeUtc(expired, now - AgingLimits.AccuracyRetention - TimeSpan.FromDays(1));
            File.SetLastWriteTimeUtc(kept, now - TimeSpan.FromDays(1));
            File.SetLastWriteTimeUtc(boundary, now - AgingLimits.AccuracyRetention);
            File.SetLastWriteTimeUtc(backup, now - TimeSpan.FromDays(400));

            var oldDay = new DateOnly(2024, 1, 1);
            var dayFile = DayPath(root, oldDay);
            Write(dayFile, "[]");
            File.SetLastWriteTimeUtc(dayFile, now - TimeSpan.FromDays(400));

            Assert.Equal(1, service.DeleteExpiredAccuracy());
            Assert.False(File.Exists(expired));
            Assert.True(File.Exists(kept));
            Assert.True(File.Exists(boundary));
            Assert.True(File.Exists(backup));
            Assert.True(File.Exists(dayFile));

            Write(expired, "[]");
            File.SetLastWriteTimeUtc(expired, now - AgingLimits.AccuracyRetention - TimeSpan.FromDays(1));
            await new HistoryRecorder(service).StartAsync(CancellationToken.None);
            Assert.False(File.Exists(expired));
            Assert.True(File.Exists(dayFile));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task Restart_marks_a_recent_unfinished_run_interrupted_and_the_report_contains_it()
    {
        var (service, root, clock) = Create(Noon);
        try
        {
            var now = clock.GetUtcNow();
            await service.RecordSessionAsync(Session("recent", now - TimeSpan.FromDays(5)));
            await service.RecordSessionAsync(Session("exact", now - AgingLimits.InterruptedLookback));
            await service.RecordSessionAsync(Session("stale", now - AgingLimits.InterruptedLookback - TimeSpan.FromSeconds(1)));
            await service.RecordSessionAsync(Session(
                "done",
                now - TimeSpan.FromDays(2),
                now - TimeSpan.FromDays(1),
                StoredFinalState.Completed,
                success: true));

            var reported = new List<string>();
            var recorder = new HistoryRecorder(service)
            {
                RefreshEndDayReport = (day, _) =>
                {
                    var ended = service.Query(new HistoryQuery())
                        .Where(session => session.EndTime is { } end && LocalDay(end) == day)
                        .ToList();
                    var path = AppPaths.Combine(root, AppPaths.DailyReportFile(day));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var body = string.Join(
                        Environment.NewLine,
                        ended.Select(session => $"{session.Id}\t{session.FinalState}\t{session.FailureReason}"));
                    File.WriteAllText(path, body);
                    reported.Add(body);
                    return Task.CompletedTask;
                },
            };

            await recorder.StartAsync(CancellationToken.None);

            var endDay = DateOnly.FromDateTime(now.UtcDateTime);
            var report = Assert.Single(reported);
            Assert.Contains("recent", report, StringComparison.Ordinal);
            Assert.Contains("exact", report, StringComparison.Ordinal);
            Assert.Contains(StoredFinalState.Interrupted, report, StringComparison.Ordinal);
            Assert.Contains(StoredFinalState.InterruptedReason, report, StringComparison.Ordinal);
            Assert.DoesNotContain("stale", report, StringComparison.Ordinal);
            Assert.DoesNotContain("done", report, StringComparison.Ordinal);
            Assert.Equal(report, File.ReadAllText(ReportPath(root, endDay)));

            var recent = service.Query(new HistoryQuery()).Single(session => session.Id == "recent");
            Assert.Contains(
                "\"FinalState\": \"Interrupted\"",
                File.ReadAllText(DayPath(root, LocalDay(recent.StartTime))),
                StringComparison.Ordinal);
            Assert.Equal(StoredFinalState.Interrupted, recent.FinalState);
            Assert.False(recent.IsSuccess);
            Assert.Equal(now, recent.EndTime);
            Assert.Contains(StoredFinalState.InterruptedReason, recent.FailureReason, StringComparison.Ordinal);
            Assert.Equal(endDay, LocalDay(recent.EndTime!.Value));
            Assert.Equal(
                DateOnly.FromDateTime((now - TimeSpan.FromDays(5)).UtcDateTime),
                LocalDay(recent.StartTime));

            var stale = service.Query(new HistoryQuery()).Single(session => session.Id == "stale");
            Assert.Null(stale.EndTime);
            Assert.Null(stale.FinalState);

            var done = service.Query(new HistoryQuery()).Single(session => session.Id == "done");
            Assert.Equal(StoredFinalState.Completed, done.FinalState);
            Assert.True(done.IsSuccess);
            Assert.Equal(now - TimeSpan.FromDays(1), done.EndTime);

            var endTime = recent.EndTime;
            reported.Clear();
            await recorder.StartAsync(CancellationToken.None);
            Assert.Empty(reported);
            Assert.Equal(endTime, service.Query(new HistoryQuery()).Single(session => session.Id == "recent").EndTime);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task Upsert_replaces_the_same_id_and_stores_accuracy_separately_with_text_enums()
    {
        var (service, root, _) = Create(Noon);
        try
        {
            var start = Noon - TimeSpan.FromHours(2);
            var accuracy = new AccuracyRecord
            {
                Time = start.UtcDateTime,
                Cycle = 10,
                AxisId = 7,
                AxisName = "探针轴",
                Target = "End",
                TargetPos = 12.5,
                ActualPos = 12.4,
                Deviation = 0.1,
                Pass = false,
                LoadStatus = AxisLoadStatus.Load,
                SpeedName = "WorkSpeed",
            };
            var session = Session("run-1", start, runMode: RunMode.Duration);
            session.Operator = "张三";
            session.AccuracyRecords.Add(accuracy);
            session.Events.Add(new RunEvent { Time = start.UtcDateTime, Level = "Info", Message = "开始" });
            session.CompletedCycles = 3;

            await service.RecordSessionAsync(session);
            await service.RecordSessionAsync(Session("run-2", start + TimeSpan.FromMinutes(1)));
            session.CompletedCycles = 8;
            session.AccuracyRecords.Clear();
            await service.RecordSessionAsync(session);

            var day = JsonNode.Parse(File.ReadAllText(DayPath(root, LocalDay(start))))!.AsArray();
            Assert.Equal(2, day.Count);
            Assert.Equal("run-1", day[0]!["Id"]!.GetValue<string>());
            Assert.Equal(8, day[0]!["CompletedCycles"]!.GetValue<int>());
            Assert.Equal("Duration", day[0]!["RunMode"]!.GetValue<string>());
            Assert.Equal("开始", day[0]!["Events"]![0]!["Message"]!.GetValue<string>());
            Assert.Empty(day[0]!["AccuracyRecords"]!.AsArray());
            Assert.DoesNotContain("探针轴", File.ReadAllText(DayPath(root, LocalDay(start))), StringComparison.Ordinal);
            Assert.Equal("run-2", day[1]!["Id"]!.GetValue<string>());

            var loadedAccuracy = service.GetAccuracy("run-1");
            var check = Assert.Single(loadedAccuracy!);
            Assert.Equal(7, check.AxisId);
            Assert.Equal("End", check.Target);
            Assert.Equal(12.5, check.TargetPos);
            Assert.Equal(AxisLoadStatus.Load, check.LoadStatus);
            var accuracyJson = JsonNode.Parse(File.ReadAllText(AccuracyPath(root, "run-1")))!.AsArray()[0]!;
            Assert.Equal(JsonValueKind.Number, accuracyJson["AxisId"]!.GetValueKind());
            Assert.Equal("End", accuracyJson["Target"]!.GetValue<string>());
            Assert.Equal("Load", accuracyJson["LoadStatus"]!.GetValue<string>());

            var queried = service.Query(new HistoryQuery()).Single(row => row.Id == "run-1");
            Assert.Empty(queried.AccuracyRecords);
            Assert.Equal(8, queried.CompletedCycles);
            Assert.NotEmpty(session.Events);

            var moved = Session("run-1", start + TimeSpan.FromDays(1));
            moved.CompletedCycles = 9;
            await service.RecordSessionAsync(moved);
            Assert.DoesNotContain(
                "run-1",
                File.ReadAllText(DayPath(root, LocalDay(start))),
                StringComparison.Ordinal);
            Assert.Equal(9, service.Query(new HistoryQuery()).Single(row => row.Id == "run-1").CompletedCycles);
            Assert.Equal(LocalDay(start + TimeSpan.FromDays(1)), LocalDay(
                service.Query(new HistoryQuery()).Single(row => row.Id == "run-1").StartTime));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task Legacy_day_and_accuracy_files_roundtrip_numeric_enums_and_unknown_fields()
    {
        var (service, root, _) = Create(Noon);
        try
        {
            var day = new DateOnly(2026, 12, 1);
            Write(DayPath(root, day), """
                [
                  {
                    "Id": "legacy-1",
                    "Operator": "张三",
                    "StartTime": "2026-12-01T08:00:00+00:00",
                    "EndTime": "2026-12-01T09:00:00+00:00",
                    "RunMode": 1,
                    "FinalState": "Completed",
                    "IsSuccess": true,
                    "Stats": { "CycleCount": 4 },
                    "Events": [ { "Time": "2026-12-01T08:01:00", "Level": "Info", "Message": "开始" } ],
                    "Faults": [ { "Timestamp": "2026-12-01T08:02:00", "Code": "E1", "Message": "轴报警" } ],
                    "ExtraNote": "keep-me"
                  }
                ]
                """);
            Write(AccuracyPath(root, "legacy-1"), """
                [
                  {
                    "Time": "2026-12-01T08:30:00",
                    "Cycle": 10,
                    "AxisId": 3,
                    "AxisName": "X",
                    "Target": "Start",
                    "TargetPos": 1.25,
                    "ActualPos": 1.25,
                    "Deviation": 0,
                    "Pass": true,
                    "LoadStatus": 1
                  },
                  {
                    "AxisId": 4,
                    "Target": "End",
                    "TargetPos": 9,
                    "LoadStatus": "NoLoad"
                  }
                ]
                """);

            var legacy = Assert.Single(service.Query(new HistoryQuery()));
            Assert.Equal("legacy-1", legacy.Id);
            Assert.Equal(RunMode.Duration, legacy.RunMode);
            Assert.Equal(StoredFinalState.Completed, legacy.FinalState);
            Assert.Equal("张三", legacy.Operator);
            Assert.Equal(4, legacy.Stats.CycleCount);
            Assert.Equal("开始", legacy.Events[0].Message);
            Assert.Equal("E1", legacy.Faults[0].Code);
            Assert.Equal("keep-me", legacy.ExtensionData!["ExtraNote"].GetString());

            var checks = service.GetAccuracy("legacy-1");
            Assert.Equal(3, checks![0].AxisId);
            Assert.Equal("Start", checks[0].Target);
            Assert.Equal(1.25, checks[0].TargetPos);
            Assert.Equal(AxisLoadStatus.Load, checks[0].LoadStatus);
            Assert.Equal(4, checks[1].AxisId);
            Assert.Equal("End", checks[1].Target);
            Assert.Equal(AxisLoadStatus.NoLoad, checks[1].LoadStatus);

            await service.RecordSessionAsync(Session("legacy-2", new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)));

            var rewritten = JsonNode.Parse(File.ReadAllText(DayPath(root, day)))!.AsArray();
            Assert.Equal("Duration", rewritten[0]!["RunMode"]!.GetValue<string>());
            Assert.Equal("Completed", rewritten[0]!["FinalState"]!.GetValue<string>());
            Assert.Equal("keep-me", rewritten[0]!["ExtraNote"]!.GetValue<string>());
            Assert.Equal("legacy-2", rewritten[1]!["Id"]!.GetValue<string>());
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task Corrupt_day_and_accuracy_files_are_renamed_to_corrupt()
    {
        var (service, root, _) = Create(Noon);
        try
        {
            var day = DayPath(root, new DateOnly(2026, 12, 15));
            Write(day, "not-json");
            Write(AccuracyPath(root, "bad-run"), "{");

            Assert.Empty(service.Query(new HistoryQuery()));
            Assert.False(File.Exists(day));
            Assert.True(File.Exists(day + ".corrupt"));
            Assert.Null(service.GetAccuracy("bad-run"));
            Assert.False(File.Exists(AccuracyPath(root, "bad-run")));
            Assert.True(File.Exists(AccuracyPath(root, "bad-run") + ".corrupt"));
            Assert.Null(service.GetAccuracy("missing-run"));

            await service.RecordSessionAsync(Session("after-corrupt", Noon));
            Assert.Equal("after-corrupt", Assert.Single(service.Query(new HistoryQuery())).Id);

            await Assert.ThrowsAsync<ArgumentException>(() => service.RecordSessionAsync(new AgingSessionRecord()));
            Assert.Throws<ArgumentException>(() => service.GetAccuracy("a/b"));
            await Assert.ThrowsAsync<ArgumentNullException>(() => service.RecordSessionAsync(null!));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public void Query_filters_by_local_day_and_operator_and_returns_one_row_per_id()
    {
        var (service, root, _) = Create(Noon);
        try
        {
            Write(DayPath(root, new DateOnly(2026, 12, 1)), """
                [
                  { "Id": "a", "Operator": "zhang", "StartTime": "2026-12-01T01:00:00+00:00", "Stats": { "CycleCount": 1 } },
                  { "Id": "b", "Operator": "李四", "StartTime": "2026-12-01T02:00:00+00:00" }
                ]
                """);
            Write(DayPath(root, new DateOnly(2026, 12, 2)), """
                [
                  { "Id": "a", "Operator": "zhang", "StartTime": "2026-12-02T03:00:00+00:00", "Stats": { "CycleCount": 9 } },
                  { "Id": "c", "Operator": "ZHANG", "StartTime": "2026-12-02T04:00:00+00:00" }
                ]
                """);
            Write(DayPath(root, new DateOnly(2026, 12, 3)), """
                [ { "Id": "d", "Operator": "zhang", "StartTime": "2026-12-03T05:00:00+00:00" } ]
                """);

            var all = service.Query(new HistoryQuery());
            Assert.Equal(["b", "a", "c", "d"], all.Select(row => row.Id).ToArray());
            Assert.Equal(9, all.Single(row => row.Id == "a").Stats.CycleCount);

            var zhang = service.Query(new HistoryQuery { OperatorName = "  Zhang " });
            Assert.Equal(["a", "c", "d"], zhang.Select(row => row.Id).ToArray());

            var oneDay = service.Query(new HistoryQuery
            {
                From = new DateOnly(2026, 12, 2),
                To = new DateOnly(2026, 12, 2),
            });
            Assert.Equal(["a", "c"], oneDay.Select(row => row.Id).ToArray());
            Assert.Empty(service.Query(new HistoryQuery
            {
                From = new DateOnly(2026, 12, 4),
                To = new DateOnly(2026, 12, 1),
            }));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public void Shared_json_options_still_write_enums_as_numbers()
    {
        var json = JsonSerializer.Serialize(new RunModeSample(RunMode.Duration), JsonOptions.Default);

        Assert.Contains("\"RunMode\": 1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Duration", json, StringComparison.Ordinal);
        Assert.DoesNotContain(JsonOptions.Default.Converters, converter => converter is JsonStringEnumConverter);
    }

    private static DateOnly LocalDay(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, TimeZoneInfo.Utc).DateTime);

    private static string DayPath(string root, DateOnly day) =>
        AppPaths.Combine(root, AppPaths.HistoryFile(day));

    private static string AccuracyPath(string root, string runId) =>
        AppPaths.Combine(root, AppPaths.AccuracyFile(runId));

    private static string ReportPath(string root, DateOnly day) =>
        AppPaths.Combine(root, AppPaths.DailyReportFile(day));

    private static void Write(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private static (HistoryService Service, string Root, FixedClock Clock) Create(DateTimeOffset now)
    {
        var root = Directory.CreateTempSubdirectory("agingtool-history-").FullName;
        var clock = new FixedClock(now);
        return (new HistoryService(root, clock), root, clock);
    }

    private static void Delete(string root)
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static AgingSessionRecord Session(
        string id,
        DateTimeOffset start,
        DateTimeOffset? end = null,
        string? finalState = null,
        RunMode runMode = RunMode.Cycle,
        bool success = false) => new()
    {
        Id = id,
        Operator = "操作员",
        StartTime = start,
        EndTime = end,
        FinalState = finalState,
        RunMode = runMode,
        IsSuccess = success,
        Stats = new AgingRunStats { CycleCount = 2 },
    };

    private sealed record RunModeSample(RunMode RunMode);

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
