using System.Text;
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

        await File.WriteAllTextAsync(path, "TORN-PARTIAL");
        Assert.True(temp.Log.Verify(Day).Intact);
        Assert.Empty(temp.Log.Query(new AuditQuery { Day = Day }).Entries);

        temp.Log.Record(Entry("配置", "保存配置", "续写", success: true, "operator", Morning.AddMinutes(1)));
        await temp.Log.FlushAsync();
        var text = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("TORN-PARTIAL", text, StringComparison.Ordinal);
        Assert.True(temp.Log.Verify(Day).Intact);
        Assert.Equal("续写", Assert.Single(temp.Log.Query(new AuditQuery { Day = Day }).Entries).Detail);
    }

    [Fact]
    public async Task A_broken_line_before_the_end_is_reported()
    {
        using var temp = TempAudit.Create();
        temp.Log.Record(Entry("登录", "登录失败", "完整记录", success: false, "operator", Morning));
        await temp.Log.FlushAsync();

        var path = temp.AuditPath(Day);
        var text = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, text + "not-json\n");

        var integrity = temp.Log.Verify(Day);
        Assert.False(integrity.Intact);
        Assert.Contains("被修改", integrity.Message, StringComparison.Ordinal);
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
        Assert.Contains("Time,User,Category,Action,Detail,Success", text, StringComparison.Ordinal);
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
