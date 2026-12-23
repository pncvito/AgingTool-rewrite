using AgingTool.Modules.Alarm;
using AgingTool.Modules.Audit;
using AgingTool.Modules.Auth;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using Prism.Events;

namespace AgingTool.Tests.Unit;

public class AuditGlueTests
{
    [Fact]
    public async Task Failed_login_success_logout_and_passwordless_write_audit_entries()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);

        var failed = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "wrong");
        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        await world.Auth.LogoutAsync();
        var shortcut = await world.Auth.LoginWithoutPasswordAsync();

        Assert.False(failed.Success);
        Assert.True(login.Success);
        Assert.True(shortcut.Success);

        var entries = world.Query();
        Assert.Contains(entries, entry => entry.Action == "登录" && !entry.Success && entry.User == AuthConstants.BuiltInAdmin);
        Assert.Contains(entries, entry => entry.Action == "登录" && entry.Success && (entry.Detail ?? "").Contains("初始密码", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Action == "登出" && entry.Success);
        var passwordless = Assert.Single(entries, entry => entry.Action == "免密登录" && entry.Success);
        Assert.Contains("快捷键", passwordless.Detail ?? "", StringComparison.Ordinal);
        Assert.Contains("F8", passwordless.Detail ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lockout_password_change_and_account_management_write_audit_entries()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True((await world.Auth.ChangeOwnPasswordAsync(AuthConstants.DefaultAdminPassword, "next-pass")).Success);
        Assert.True((await world.Auth.AddAccountAsync("operator", "op-pass", UserRole.Operator)).Success);
        Assert.True((await world.Auth.ResetPasswordAsync("operator", "op-next")).Success);
        Assert.True((await world.Auth.DeleteAccountAsync("operator")).Success);
        await world.Auth.LogoutAsync();

        for (var attempt = 0; attempt < AuthConstants.MaxFailedLogins; attempt++)
        {
            Assert.False((await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "wrong")).Success);
        }

        var locked = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "next-pass");
        Assert.False(locked.Success);
        Assert.Contains("锁定", locked.Message, StringComparison.Ordinal);

        var entries = world.Query();
        Assert.Contains(entries, entry => entry.Action == "修改密码" && entry.Success);
        Assert.Contains(entries, entry => entry.Action == "添加账号" && entry.Success);
        Assert.Contains(entries, entry => entry.Action == "重置密码" && entry.Success);
        Assert.Contains(entries, entry => entry.Action == "删除账号" && entry.Success);
        Assert.Contains(entries, entry => entry.Action == "登录锁定" && !entry.Success);
    }

    [Fact]
    public async Task Tampered_signature_writes_audit_and_raises_an_alarm()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        var json = File.ReadAllText(world.AccountsPath).Replace(
            "\"Role\": \"Admin\"",
            "\"Role\": \"Engineer\"",
            StringComparison.Ordinal);
        File.WriteAllText(world.AccountsPath, json);

        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        var change = await world.Auth.ChangeOwnPasswordAsync(AuthConstants.DefaultAdminPassword, "next");

        Assert.False(login.Success);
        Assert.Contains("签名", login.Message, StringComparison.Ordinal);
        Assert.False(change.Success);

        var entries = world.Query();
        Assert.Contains(entries, entry => (entry.Detail ?? "").Contains("签名", StringComparison.Ordinal) && !entry.Success);
        Assert.Contains(entries, entry => entry.Category == "告警" && (entry.Detail ?? "").Contains("签名", StringComparison.Ordinal));
        Assert.True(world.Alarms.IsActive(AlarmCode.AccountIntegrity));
        Assert.Contains("签名", world.Alarms.Active.Single(alarm => alarm.Code == AlarmCode.AccountIntegrity).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccountFileNotice_writes_audit_and_raises_an_alarm()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        File.Delete(world.AccountsPath);

        world.RestartAuth();
        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True(login.Success);
        Assert.NotNull(world.Auth.AccountFileNotice);
        var entries = world.Query();
        Assert.Contains(entries, entry => entry.Action == "账号文件校验" && (entry.Detail ?? "").Contains("校验", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Category == "告警" && entry.Action == "产生告警");
        Assert.True(world.Alarms.IsActive(AlarmCode.AccountIntegrity));
    }

    [Fact]
    public async Task Alarm_and_engine_events_write_audit_entries()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);

        world.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        world.Events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(new AgingRunUpdatedEvent(new AgingRunData
        {
            State = AgingEngineState.Running,
            Operator = "admin",
        }));
        world.Events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(new AgingRunUpdatedEvent(new AgingRunData
        {
            State = AgingEngineState.Running,
            Operator = "admin",
            Progress = 0.4,
        }));
        world.Events.GetEvent<PubSubEvent<AgingSessionFinishedEvent>>().Publish(
            new AgingSessionFinishedEvent(new AgingSessionRecord
            {
                Id = "run-1",
                Operator = "admin",
                IsSuccess = true,
            }));
        world.Alarms.Clear(AlarmCode.EmergencyStop);

        var entries = world.Query();
        Assert.Contains(entries, entry => entry.Category == "告警" && entry.Action == "产生告警" && (entry.Detail ?? "").Contains("急停", StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.Category == "告警" && entry.Action == "清除告警");
        Assert.Single(entries, entry => entry.Category == "老化" && entry.Action == "状态" && entry.Detail == "运行");
        Assert.Contains(entries, entry => entry.Category == "老化" && entry.Action == "结束" && (entry.Detail ?? "").Contains("run-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Subscriptions_survive_gc_and_stop_unsubscribes()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var failed = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "wrong");
        Assert.False(failed.Success);
        Assert.Contains(world.Query(), entry => entry.Action == "登录" && !entry.Success);

        await world.Glue.StopAsync(CancellationToken.None);
        var before = world.Query().Count;
        var again = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, "wrong-again");
        Assert.False(again.Success);
        Assert.Equal(before, world.Query().Count);
    }

    private sealed class GlueWorld : IDisposable
    {
        private GlueWorld(string root)
        {
            Root = root;
            Events = new EventAggregator();
            Log = new OperationLog(root);
            Alarms = new AlarmService(Events);
            Auth = new AuthService(root, events: Events);
            Glue = new AuditGlue(Events, Log, Alarms);
        }

        public string Root { get; }

        public EventAggregator Events { get; }

        public OperationLog Log { get; }

        public AlarmService Alarms { get; }

        public AuthService Auth { get; private set; }

        public AuditGlue Glue { get; }

        public string AccountsPath => Path.Combine(Root, "Data", "Auth", "accounts.json");

        public static GlueWorld Create() =>
            new(Directory.CreateTempSubdirectory("agingtool-glue-").FullName);

        public void RestartAuth() => Auth = new AuthService(Root, events: Events);

        public IReadOnlyList<OperationLogEntry> Query() => Log.Query(new AuditQuery()).Entries;

        public void Dispose()
        {
            Glue.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
            Directory.Delete(Root, recursive: true);
        }
    }
}
