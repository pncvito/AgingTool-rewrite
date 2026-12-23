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
    public async Task Tampered_signature_writes_audit_without_raising_an_alarm()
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
        Assert.DoesNotContain(entries, entry => entry.Category == "告警");
        Assert.Empty(world.Alarms.Active);
    }

    [Fact]
    public async Task AccountFileNotice_writes_audit_without_raising_an_alarm()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
        File.Delete(world.AccountsPath);

        world.RestartAuth();
        var login = await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        Assert.True(login.Success);
        Assert.NotNull(world.Auth.AccountFileNotice);
        var notice = Assert.Single(world.Query(), entry => entry.Action == "账号文件校验");
        Assert.Equal(world.Auth.AccountFileNotice, notice.Detail);
        Assert.False(notice.Success);
        Assert.Equal(AuditUsers.System, notice.User);
        Assert.Empty(world.Alarms.Active);
        Assert.DoesNotContain(world.Query(), entry => entry.Category == "告警");
    }

    [Fact]
    public async Task Alarm_and_engine_events_write_original_audit_entries()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);
        await world.Auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);

        world.Alarms.Raise(AlarmCode.RecipeLoadFailed, AlarmSeverity.Warning, "配方损坏");
        world.Alarms.Raise(AlarmCode.EmergencyStop, AlarmSeverity.Critical, "急停按下");
        PublishState(world, AgingEngineState.Prechecking, "用户开始");
        PublishState(world, AgingEngineState.Running, "预检通过");
        PublishState(world, AgingEngineState.Running, "进度更新");
        PublishState(world, AgingEngineState.Stopping, "用户停止");
        PublishState(world, AgingEngineState.Stopped, "已收尾");
        world.Alarms.Clear(AlarmCode.EmergencyStop);

        var entries = world.Query();
        var warning = Assert.Single(entries, entry => entry.Action == "告警产生" && (entry.Detail ?? "").Contains("配方损坏", StringComparison.Ordinal));
        Assert.Equal("[警告] 配方损坏", warning.Detail);
        Assert.True(warning.Success);
        Assert.Equal(AuditUsers.System, warning.User);

        var raised = Assert.Single(entries, entry => entry.Action == "告警产生" && (entry.Detail ?? "").Contains("急停按下", StringComparison.Ordinal));
        Assert.Equal("[严重] 急停按下", raised.Detail);
        Assert.False(raised.Success);
        Assert.Equal(AuditUsers.System, raised.User);

        var cleared = Assert.Single(entries, entry => entry.Action == "告警清除");
        Assert.Equal("急停按下", cleared.Detail);
        Assert.True(cleared.Success);
        Assert.Equal(AuditUsers.System, cleared.User);

        var start = Assert.Single(entries, entry => entry.Action == "开始老化");
        Assert.Equal("用户开始", start.Detail);
        Assert.True(start.Success);
        Assert.Equal(AuthConstants.BuiltInAdmin, start.User);

        var running = Assert.Single(entries, entry => entry.Action == "老化运行中");
        Assert.Equal("预检通过", running.Detail);
        Assert.Equal(AuditUsers.System, running.User);

        var stopping = Assert.Single(entries, entry => entry.Action == "停止老化");
        Assert.Equal("用户停止", stopping.Detail);
        Assert.Equal(AuthConstants.BuiltInAdmin, stopping.User);

        var stopped = Assert.Single(entries, entry => entry.Action == "老化结束");
        Assert.Equal("已收尾", stopped.Detail);
        Assert.Equal(AuditUsers.System, stopped.User);
    }

    [Fact]
    public async Task Precheck_failure_and_faulted_states_use_original_actions()
    {
        using var world = GlueWorld.Create();
        await world.Glue.StartAsync(CancellationToken.None);

        PublishState(world, AgingEngineState.Prechecking, "用户开始");
        PublishState(world, AgingEngineState.Faulted, "启动失败");
        PublishState(world, AgingEngineState.Idle, null);
        PublishState(world, AgingEngineState.Prechecking, "再次开始");
        PublishState(world, AgingEngineState.Faulted, "轴报警");

        var entries = world.Query();
        var startFailed = Assert.Single(entries, entry => entry.Action == "开始老化失败");
        Assert.Equal("启动失败", startFailed.Detail);
        Assert.False(startFailed.Success);
        Assert.Equal(AuditUsers.System, startFailed.User);

        var faulted = Assert.Single(entries, entry => entry.Action == "老化故障结束");
        Assert.Equal("轴报警", faulted.Detail);
        Assert.False(faulted.Success);
        Assert.Equal(AuditUsers.System, faulted.User);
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
            Glue = new AuditGlue(Events, Log, Auth);
        }

        public string Root { get; }

        public EventAggregator Events { get; }

        public OperationLog Log { get; }

        public AlarmService Alarms { get; }

        public AuthService Auth { get; private set; }

        public AuditGlue Glue { get; private set; }

        public string AccountsPath => Path.Combine(Root, "Data", "Auth", "accounts.json");

        public static GlueWorld Create() =>
            new(Directory.CreateTempSubdirectory("agingtool-glue-").FullName);

        public void RestartAuth()
        {
            Auth = new AuthService(Root, events: Events);
            GlueStopAndRecreate();
        }

        private void GlueStopAndRecreate()
        {
            Glue.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
            Glue = new AuditGlue(Events, Log, Auth);
            Glue.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        public IReadOnlyList<OperationLogEntry> Query() => Log.Query(new AuditQuery()).Entries;

        public void Dispose()
        {
            Glue.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
            Directory.Delete(Root, recursive: true);
        }
    }

    private static void PublishState(GlueWorld world, AgingEngineState state, string? reason)
    {
        world.Events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(new AgingRunUpdatedEvent(new AgingRunData
        {
            State = state,
            Operator = "admin",
            Message = reason,
        }));
    }
}
