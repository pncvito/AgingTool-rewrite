using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AgingTool.Modules.Audit;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Tests.Unit;

public class OperationLogTests
{
    private static readonly DateOnly Day = new(2026, 12, 15);
    private static readonly DateTimeOffset Morning = new(2026, 12, 15, 8, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public async Task Query_finds_login_failure_rejected_jog_and_saved_config_by_category()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "密码错误", success: false, "operator", Morning));
        temp.Log.Record(Entry("手动调试", "点动", "互锁拒绝", success: false, "operator", Morning.AddSeconds(1)));
        temp.Log.Record(Entry("配置", "保存配置", "BurnIn.json", success: true, userName: null, Morning.AddSeconds(2)));

        var login = temp.Log.Query(new AuditQuery { Day = Day, Category = "登录" });
        var jog = temp.Log.Query(new AuditQuery { Day = Day, Category = "手动调试" });
        var saved = temp.Log.Query(new AuditQuery { Day = Day, Category = "配置" });
        var all = temp.Log.Query(new AuditQuery { Day = Day });
        var asyncAll = await temp.Log.QueryAsync(new AuditQuery { Day = Day });
        Assert.Equal(all.Entries.Select(entry => entry.Action), asyncAll.Entries.Select(entry => entry.Action));

        Assert.True(login.Integrity.Intact);
        Assert.Equal("登录失败", Assert.Single(login.Entries).Action);
        Assert.Equal("密码错误", login.Entries[0].Detail);
        Assert.False(login.Entries[0].Success);
        Assert.Equal("operator", login.Entries[0].User);

        Assert.Equal("点动", Assert.Single(jog.Entries).Action);
        Assert.Contains("拒绝", jog.Entries[0].Detail, StringComparison.Ordinal);
        Assert.False(jog.Entries[0].Success);

        var savedEntry = Assert.Single(saved.Entries);
        Assert.Equal("保存配置", savedEntry.Action);
        Assert.Equal("BurnIn.json", savedEntry.Detail);
        Assert.Equal(AuditUsers.System, savedEntry.User);
        Assert.True(savedEntry.Success);

        Assert.Equal(["保存配置", "点动", "登录失败"], all.Entries.Select(entry => entry.Action).ToArray());
        Assert.Equal("手动调试", Assert.Single(temp.Log.Query(new AuditQuery { Day = Day, Keyword = "互锁" }).Entries).Category);
        Assert.Equal(2, temp.Log.Query(new AuditQuery { Day = Day, UserName = "OPERATOR" }).Entries.Count);
        Assert.Equal(2, temp.Log.Query(new AuditQuery { Day = Day, UserName = "era" }).Entries.Count);
        Assert.Equal(2, temp.Log.Query(new AuditQuery { Day = Day, UserName = "  era  " }).Entries.Count);

        var text = await File.ReadAllTextAsync(temp.AuditPath(Day));
        Assert.Contains("\"Action\":", text, StringComparison.Ordinal);
        Assert.Contains("\"Detail\":", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Message\":", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_reports_a_modified_line()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "detail-token", success: false, "operator", Morning));
        temp.Log.Record(Entry("配置", "保存配置", "kept", success: true, "operator", Morning.AddSeconds(1)));
        await temp.Log.FlushAsync();

        var path = temp.AuditPath(Day);
        var lines = await File.ReadAllLinesAsync(path);
        lines[0] = lines[0].Replace("detail-token", "tampered-token", StringComparison.Ordinal);
        await File.WriteAllLinesAsync(path, lines);

        var result = temp.Log.Query(new AuditQuery { Day = Day });
        var verify = temp.Log.Verify(Day);

        Assert.False(result.Integrity.Intact);
        Assert.Contains("被修改", result.Integrity.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("缺失", result.Integrity.Message, StringComparison.Ordinal);
        Assert.Equal(verify.Message, result.Integrity.Message);
        Assert.Contains(result.Entries, entry => entry.Detail == "tampered-token");
        Assert.Contains(result.Entries, entry => entry.Detail == "kept");
    }

    [Fact]
    public async Task Legacy_line_without_a_hash_chain_is_not_tampering()
    {
        using var temp = TempAudit.Create();
        var path = temp.AuditPath(Day);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var legacy = """{"Time":"2026-12-15T07:00:00+08:00","User":"admin","Category":"登录","Action":"登录失败","Detail":"旧记录","Success":false}""";
        await File.WriteAllTextAsync(path, legacy + "\n");

        var before = temp.Log.Query(new AuditQuery { Day = Day });
        Assert.True(before.Integrity.Intact);
        Assert.Equal("", before.Integrity.Message);
        Assert.Equal("旧记录", Assert.Single(before.Entries).Detail);
        Assert.Equal("登录失败", before.Entries[0].Action);
        Assert.True(temp.Log.Verify(Day).Intact);

        temp.Log.Record(Entry("配置", "保存配置", "新记录", success: true, "admin", Morning));
        await temp.Log.FlushAsync();

        var after = temp.Log.Query(new AuditQuery { Day = Day });
        Assert.True(after.Integrity.Intact);
        Assert.Equal(["保存配置", "登录失败"], after.Entries.Select(entry => entry.Action).ToArray());
        Assert.Contains("\"Chain\":", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trailing_partial_line_is_not_tampering()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "完整记录", success: false, "operator", Morning));
        await temp.Log.FlushAsync();

        var path = temp.AuditPath(Day);
        await File.AppendAllTextAsync(path, "TORN-PARTIAL");

        var torn = temp.Log.Query(new AuditQuery { Day = Day });
        Assert.True(torn.Integrity.Intact);
        Assert.Equal("完整记录", Assert.Single(torn.Entries).Detail);
        Assert.True(temp.Log.Verify(Day).Intact);

        temp.Log.Record(Entry("配置", "保存配置", "续写", success: true, "operator", Morning.AddMinutes(1)));
        await temp.Log.FlushAsync();
        var kept = await File.ReadAllTextAsync(path);
        Assert.Contains("TORN-PARTIAL\n", kept, StringComparison.Ordinal);
        Assert.Contains("完整记录", kept, StringComparison.Ordinal);
        Assert.True(temp.Log.Verify(Day).Intact);
        Assert.Equal(2, temp.Log.Query(new AuditQuery { Day = Day }).Entries.Count);

        await File.WriteAllTextAsync(path, "TORN-PARTIAL");
        Assert.True(temp.Log.Verify(Day).Intact);
        Assert.Empty(temp.Log.Query(new AuditQuery { Day = Day }).Entries);

        var restarted = new OperationLog(temp.Directory);
        restarted.Record(Entry("配置", "保存配置", "续写", success: true, "operator", Morning.AddMinutes(1)));
        await restarted.FlushAsync();
        var rewritten = await File.ReadAllTextAsync(path);
        Assert.StartsWith("TORN-PARTIAL\n", rewritten, StringComparison.Ordinal);
        Assert.True(restarted.Verify(Day).Intact);
        Assert.Equal("续写", Assert.Single(restarted.Query(new AuditQuery { Day = Day }).Entries).Detail);
    }

    [Fact]
    public async Task A_damaged_line_before_the_end_is_not_modified()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "完整记录", success: false, "operator", Morning));
        await temp.Log.FlushAsync();

        var path = temp.AuditPath(Day);
        var text = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, text + "{\"Time\":\"20\n");

        var integrity = temp.Log.Verify(Day);
        Assert.True(integrity.Intact);
        Assert.DoesNotContain("被修改", integrity.Message, StringComparison.Ordinal);
        Assert.Equal("完整记录", Assert.Single(temp.Log.Query(new AuditQuery { Day = Day }).Entries).Detail);
    }

    [Fact]
    public async Task A_deleted_line_is_reported_as_missing()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "one", success: false, "operator", Morning));
        temp.Log.Record(Entry("手动调试", "点动", "two", success: false, "operator", Morning.AddSeconds(1)));
        temp.Log.Record(Entry("配置", "保存配置", "three", success: true, "operator", Morning.AddSeconds(2)));
        await temp.Log.FlushAsync();

        var path = temp.AuditPath(Day);
        var lines = await File.ReadAllLinesAsync(path);
        await File.WriteAllLinesAsync(path, [lines[0], lines[2]]);

        var integrity = temp.Log.Verify(Day);
        Assert.False(integrity.Intact);
        Assert.Contains("缺失", integrity.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("被修改", integrity.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FlushAsync_writes_queued_records_and_stop_flushes()
    {
        using var temp = TempAudit.Create();
        var path = temp.AuditPath(Day);
        temp.Log.Record(Entry("登录", "登录失败", "queued", success: false, "operator", Morning));
        Assert.False(File.Exists(path));

        await temp.Log.FlushAsync();
        var afterFlush = await File.ReadAllTextAsync(path);
        Assert.Contains("\"Action\":\"登录失败\"", afterFlush, StringComparison.Ordinal);
        Assert.Contains("\"Detail\":\"queued\"", afterFlush, StringComparison.Ordinal);
        Assert.Contains("\"Prev\":", afterFlush, StringComparison.Ordinal);
        Assert.Contains("\"Chain\":", afterFlush, StringComparison.Ordinal);
        Assert.Single(File.ReadAllLines(path));

        temp.Log.Record(Entry("配置", "保存配置", "still-queued", success: true, "operator", Morning.AddSeconds(1)));
        Assert.Single(File.ReadAllLines(path));
        await temp.Log.FlushAsync();
        Assert.Equal(2, File.ReadAllLines(path).Length);
        Assert.True(temp.Log.Verify(Day).Intact);

        var restarted = new OperationLog(temp.Directory);
        restarted.Record(Entry("配置", "保存配置", "restarted", success: true, "operator", Morning.AddSeconds(2)));
        await restarted.FlushAsync();
        Assert.True(restarted.Verify(Day).Intact);

        var queue = new AuditWriteQueue(temp.Log);
        await queue.StartAsync(CancellationToken.None);
        temp.Log.Record(Entry("手动调试", "点动", "flush-on-stop", success: false, "operator", Morning.AddSeconds(3)));
        await queue.StopAsync(CancellationToken.None);

        var stopped = await File.ReadAllTextAsync(path);
        Assert.Contains("flush-on-stop", stopped, StringComparison.Ordinal);
        Assert.True(temp.Log.Verify(Day).Intact);

        var unstarted = TempAudit.Create();
        try
        {
            var background = new AuditWriteQueue(unstarted.Log);
            unstarted.Log.Record(Entry("登录", "登录失败", "stop-without-start", success: false, "operator", Morning));
            Assert.False(File.Exists(unstarted.AuditPath(Day)));
            await background.StopAsync(CancellationToken.None);
            Assert.Contains("stop-without-start", await File.ReadAllTextAsync(unstarted.AuditPath(Day)), StringComparison.Ordinal);
        }
        finally
        {
            unstarted.Dispose();
        }
    }

    [Fact]
    public async Task ExportCsv_writes_bom_and_action_detail_columns()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "=1+1", success: false, "operator", Morning));
        temp.Log.Record(Entry("配置", "保存配置", "BurnIn.json", success: true, "admin", Morning.AddSeconds(1)));

        var csv = Path.Combine(temp.Directory, "OperationLog_20261215.csv");
        var exported = await temp.Log.ExportCsvAsync(new AuditQuery { Day = Day, Category = "登录" }, csv);

        Assert.True(exported.Success);
        var bytes = await File.ReadAllBytesAsync(csv);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("时间,用户,类别,操作,详情,结果", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Time,User,Category,Action,Detail,Success", text, StringComparison.Ordinal);
        Assert.Contains("登录失败", text, StringComparison.Ordinal);
        Assert.Contains("'=1+1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("保存配置", text, StringComparison.Ordinal);
        Assert.Contains(",失败", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_returns_every_match_past_the_screen_limit()
    {
        using var temp = TempAudit.Create();
        for (var index = 0; index < 1001; index++)
        {
            temp.Log.Record(Entry(
                "登录",
                "登录失败",
                index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                success: false,
                "operator",
                Morning.AddSeconds(index)));
        }

        var result = temp.Log.Query(new AuditQuery { Day = Day });

        Assert.True(result.Integrity.Intact);
        Assert.Equal(1001, result.Entries.Count);
        Assert.Equal("1000", result.Entries[0].Detail);
        Assert.Equal("0", result.Entries[^1].Detail);
    }

    [Fact]
    public async Task Original_chain_file_verifies_and_appended_lines_keep_that_format()
    {
        using var temp = TempAudit.Create();
        var day = new DateOnly(2026, 12, 10);
        var record = """{"Time":"2026-12-10T09:30:00+08:00","User":"admin","Category":"登录","Action":"登录失败","Detail":null,"Success":false}""";
        var path = temp.AuditPath(day);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, OriginalLine(record, "") + "\n");

        var read = temp.Log.Query(new AuditQuery { Day = day });
        Assert.True(read.Integrity.Intact);
        var entry = Assert.Single(read.Entries);
        Assert.Equal("登录失败", entry.Action);
        Assert.Null(entry.Detail);
        Assert.Equal(OriginalChain("", record), entry.Chain);

        temp.Log.Record(Entry(
            "配置",
            "保存配置",
            "续写",
            success: true,
            "admin",
            new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.FromHours(8))));
        await temp.Log.FlushAsync();

        var appended = File.ReadAllLines(path)[1];
        var chain = ChainOf(appended);
        Assert.Contains(",\"Prev\":\"" + entry.Chain + "\",\"Chain\":\"" + chain + "\"}", appended, StringComparison.Ordinal);
        Assert.Equal(32, chain.Length);
        Assert.Equal(chain, chain.ToUpperInvariant());
        Assert.True(temp.Log.Verify(day).Intact);
    }

    [Fact]
    public async Task Chain_continues_across_days_and_a_deleted_day_is_missing()
    {
        using var temp = TempAudit.Create();
        var day1 = new DateOnly(2026, 12, 10);
        var day2 = new DateOnly(2026, 12, 11);
        var day3 = new DateOnly(2026, 12, 12);
        temp.Log.Record(Entry("登录", "登录失败", "d1", success: false, "operator", new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("配置", "保存配置", "d2", success: true, "operator", new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.FromHours(8))));
        await temp.Log.FlushAsync();

        var chain1 = ChainOf(File.ReadAllLines(temp.AuditPath(day1)).Single());
        var line2 = File.ReadAllLines(temp.AuditPath(day2)).Single();
        Assert.Contains("\"Prev\":\"" + chain1 + "\"", line2, StringComparison.Ordinal);
        Assert.True(temp.Log.Query(new AuditQuery()).Integrity.Intact);

        var restarted = new OperationLog(temp.Directory);
        restarted.Record(Entry("手动调试", "点动", "d3", success: false, "operator", new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.FromHours(8))));
        await restarted.FlushAsync();
        var chain2 = ChainOf(line2);
        Assert.Contains("\"Prev\":\"" + chain2 + "\"", File.ReadAllLines(temp.AuditPath(day3)).Single(), StringComparison.Ordinal);
        Assert.True(restarted.Verify(day3).Intact);

        File.Delete(temp.AuditPath(day2));
        var afterDelete = restarted.Query(new AuditQuery());
        Assert.False(afterDelete.Integrity.Intact);
        Assert.Contains("缺失", afterDelete.Integrity.Message, StringComparison.Ordinal);
        Assert.Contains("缺失", restarted.Verify(day3).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clock_rollback_does_not_report_a_missing_chain()
    {
        using var temp = TempAudit.Create();
        var day10 = new DateOnly(2026, 12, 10);
        var day11 = new DateOnly(2026, 12, 11);
        var day12 = new DateOnly(2026, 12, 12);
        temp.Log.Record(Entry("登录", "登录失败", "d10", success: false, "operator", new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("配置", "保存配置", "d12", success: true, "operator", new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("手动调试", "点动", "d11", success: false, "operator", new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.FromHours(8))));
        await temp.Log.FlushAsync();

        var all = temp.Log.Query(new AuditQuery());
        Assert.True(all.Integrity.Intact);
        Assert.Equal("", all.Integrity.Message);
        Assert.Equal(["保存配置", "点动", "登录失败"], all.Entries.Select(entry => entry.Action).ToArray());

        Assert.True(temp.Log.Verify(day10).Intact);
        Assert.False(temp.Log.Verify(day11).Intact);
        Assert.Equal("2026-12-11 第 1 行之前的记录缺失（被删除过）", temp.Log.Verify(day11).Message);
        Assert.False(temp.Log.Verify(day12).Intact);
        Assert.Equal("2026-12-12 第 1 行之前的记录缺失（被删除过）", temp.Log.Verify(day12).Message);
        Assert.Equal("2026-12-11 第 1 行之前的记录缺失（被删除过）", temp.Log.Query(new AuditQuery { Day = day11 }).Integrity.Message);
        Assert.Equal("2026-12-12 第 1 行之前的记录缺失（被删除过）", temp.Log.Query(new AuditQuery { Day = day12 }).Integrity.Message);
    }

    [Fact]
    public async Task Clock_rollback_appended_to_an_earlier_day_is_missing_only_on_that_day()
    {
        using var temp = TempAudit.Create();
        var day10 = new DateOnly(2026, 12, 10);
        var day11 = new DateOnly(2026, 12, 11);
        temp.Log.Record(Entry("登录", "登录失败", "first", success: false, "operator", new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("配置", "保存配置", "middle", success: true, "operator", new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("手动调试", "点动", "rolled-back", success: false, "operator", new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(8))));
        await temp.Log.FlushAsync();

        Assert.True(temp.Log.Query(new AuditQuery()).Integrity.Intact);
        Assert.True(temp.Log.Verify(day11).Intact);
        Assert.False(temp.Log.Verify(day10).Intact);
        Assert.Equal("2026-12-10 第 2 行之前的记录缺失（被删除过）", temp.Log.Verify(day10).Message);
        Assert.Equal("2026-12-10 第 2 行之前的记录缺失（被删除过）", temp.Log.Query(new AuditQuery { Day = day10 }).Integrity.Message);
    }

    [Fact]
    public async Task A_deleted_line_after_a_clock_rollback_is_missing()
    {
        using var temp = TempAudit.Create();
        var day10 = new DateOnly(2026, 12, 10);
        var day11 = new DateOnly(2026, 12, 11);
        var day12 = new DateOnly(2026, 12, 12);
        temp.Log.Record(Entry("登录", "登录失败", "d10", success: false, "operator", new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("配置", "保存配置", "d12", success: true, "operator", new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.FromHours(8))));
        temp.Log.Record(Entry("手动调试", "点动", "d11", success: false, "operator", new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.FromHours(8))));
        await temp.Log.FlushAsync();

        File.Delete(temp.AuditPath(day12));

        var all = temp.Log.Query(new AuditQuery());
        Assert.False(all.Integrity.Intact);
        Assert.Contains("缺失", all.Integrity.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("被修改", all.Integrity.Message, StringComparison.Ordinal);
        Assert.False(temp.Log.Verify(day11).Intact);
        Assert.Contains("缺失", temp.Log.Verify(day11).Message, StringComparison.Ordinal);
        Assert.True(temp.Log.Verify(day10).Intact);
    }

    [Fact]
    public async Task Lowercase_prev_is_read_as_an_old_format_line()
    {
        using var temp = TempAudit.Create();
        var first = """{"Time":"2026-12-15T08:00:00+08:00","User":"admin","Category":"登录","Action":"登录失败","Detail":"one","Success":false}""";
        var firstLine = OriginalLine(first, "");
        var chain = ChainOf(firstLine);
        var second = """{"Time":"2026-12-15T08:00:01+08:00","User":"admin","Category":"配置","Action":"保存配置","Detail":"two","Success":true}""";
        var lowerPrev = chain.ToLowerInvariant();
        var secondLine = second[..^1] + ",\"Prev\":\"" + lowerPrev + "\",\"Chain\":\"" + OriginalChain(lowerPrev, second) + "\"}";
        var path = temp.AuditPath(Day);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, firstLine + "\n" + secondLine + "\n");

        var integrity = temp.Log.Verify(Day);
        Assert.True(integrity.Intact);
        Assert.DoesNotContain("缺失", integrity.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("被修改", integrity.Message, StringComparison.Ordinal);
        Assert.Equal(2, temp.Log.Query(new AuditQuery { Day = Day }).Entries.Count);
    }

    [Fact]
    public async Task Newest_file_of_only_old_lines_starts_a_new_chain()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "d10", success: false, "operator", new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.FromHours(8))));
        await temp.Log.FlushAsync();

        var newest = temp.AuditPath(new DateOnly(2026, 12, 12));
        Directory.CreateDirectory(Path.GetDirectoryName(newest)!);
        await File.WriteAllTextAsync(
            newest,
            """{"Time":"2026-12-12T08:00:00+08:00","User":"admin","Category":"登录","Action":"登录失败","Detail":"旧记录","Success":false}""" + "\n");

        var restarted = new OperationLog(temp.Directory);
        restarted.Record(Entry("配置", "保存配置", "续写", success: true, "admin", new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.FromHours(8))));
        await restarted.FlushAsync();

        var added = File.ReadAllLines(newest)[1];
        Assert.Contains(",\"Prev\":\"\",\"Chain\":\"", added, StringComparison.Ordinal);
        Assert.True(restarted.Query(new AuditQuery()).Integrity.Intact);
    }

    [Fact]
    public async Task Lowercase_chain_is_not_checked_as_a_hash_line()
    {
        using var temp = TempAudit.Create();
        var record = """{"Time":"2026-12-15T08:00:00+08:00","User":"admin","Category":"登录","Action":"登录失败","Detail":"x","Success":false}""";
        var chain = OriginalChain("", record).ToLowerInvariant();
        var line = record[..^1] + ",\"Prev\":\"\",\"Chain\":\"" + chain + "\"}";
        line = line.Replace("\"Detail\":\"x\"", "\"Detail\":\"y\"", StringComparison.Ordinal);
        var path = temp.AuditPath(Day);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, line + "\n");

        var integrity = temp.Log.Verify(Day);
        Assert.True(integrity.Intact);
        Assert.DoesNotContain("被修改", integrity.Message, StringComparison.Ordinal);
        Assert.Equal("y", Assert.Single(temp.Log.Query(new AuditQuery { Day = Day }).Entries).Detail);
    }

    [Fact]
    public async Task Null_detail_is_written_as_null()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(new OperationLogWrite
        {
            Category = "配置",
            Action = "保存配置",
            Detail = null,
            Success = true,
            UserName = "admin",
            Time = Morning,
        });
        await temp.Log.FlushAsync();

        var text = await File.ReadAllTextAsync(temp.AuditPath(Day));
        Assert.Contains("\"Detail\":null", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Detail\":\"\"", text, StringComparison.Ordinal);
        Assert.True(temp.Log.Verify(Day).Intact);

        temp.Log.Record(new OperationLogWrite
        {
            Category = "配置",
            Action = "保存配置",
            Detail = "   ",
            Success = true,
            UserName = "admin",
            Time = Morning.AddMinutes(1),
        });
        await temp.Log.FlushAsync();
        var spaced = await File.ReadAllTextAsync(temp.AuditPath(Day));
        Assert.DoesNotContain("\"Detail\":\"   \"", spaced, StringComparison.Ordinal);
        Assert.Equal(2, spaced.Split("\"Detail\":null").Length - 1);
        Assert.True(temp.Log.Verify(Day).Intact);
    }

    private static string OriginalChain(string prev, string recordJson)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(prev + "|" + recordJson));
        return Convert.ToHexString(hash.AsSpan(0, 16));
    }

    private static string OriginalLine(string recordJson, string prev) =>
        recordJson[..^1] + ",\"Prev\":\"" + prev + "\",\"Chain\":\"" + OriginalChain(prev, recordJson) + "\"}";

    private static string ChainOf(string line)
    {
        var match = Regex.Match(line, ",\"Prev\":\"([^\"]*)\",\"Chain\":\"([0-9A-F]{32})\"}$");
        Assert.True(match.Success, line);
        var recordJson = line[..match.Index] + "}";
        var chain = match.Groups[2].Value;
        Assert.Equal(OriginalChain(match.Groups[1].Value, recordJson), chain);
        return chain;
    }

    private static OperationLogWrite Entry(
        string category,
        string action,
        string detail,
        bool success,
        string? userName,
        DateTimeOffset time) =>
        new()
        {
            Category = category,
            Action = action,
            Detail = detail,
            Success = success,
            UserName = userName,
            Time = time,
        };

    private sealed class TempAudit : IDisposable
    {
        private TempAudit(string directory)
        {
            Directory = directory;
            Log = new OperationLog(directory);
        }

        public string Directory { get; }

        public OperationLog Log { get; }

        public static TempAudit Create() =>
            new(System.IO.Directory.CreateTempSubdirectory("agingtool-audit-").FullName);

        public string AuditPath(DateOnly day) => AppPaths.Combine(Directory, AppPaths.AuditFile(day));

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
