using AgingTool.App;
using AgingTool.Modules.Audit;
using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Alarm;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Infrastructure;
using AgingTool.Shared.Kernel;
using Prism.Events;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Tests.Integration;

public class AuditGlueCompositionTests
{
    [Fact]
    public async Task Started_glue_records_auth_alarm_and_engine_events_then_stops()
    {
        var container = LoadModules(out var orchestrator);
        var events = container.Resolve<IEventAggregator>();
        var log = container.Resolve<IOperationLog>();
        var alarms = container.Resolve<IAlarmService>();
        var glue = container.Resolve<AuditGlue>();

        await orchestrator.StartAsync();
        try
        {
            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                AuthConstants.BuiltInAdmin,
                "账号",
                "登录",
                "用户名或密码错误。",
                Success: false));
            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                AuthConstants.BuiltInAdmin,
                "账号",
                "登录",
                "登录成功。",
                Success: true));
            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                AuthConstants.BuiltInAdmin,
                "账号",
                "登出",
                "已退出登录。",
                Success: true));
            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                AuthConstants.BuiltInAdmin,
                "账号",
                "免密登录",
                "维护快捷键 Ctrl+Shift+Alt+F8 免密登录管理员。",
                Success: true));
            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                AuthConstants.BuiltInAdmin,
                "账号",
                "登录",
                "账号签名校验未通过。",
                Success: false,
                SignatureTampered: true));
            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                AuditUsers.System,
                "账号",
                "账号文件校验",
                "账号文件校验：账号文件缺失或损坏，已恢复默认管理员 admin。",
                Success: false,
                AccountFileNotice: true));

            alarms.Raise(AlarmCode.SafetyDoorOpen, AlarmSeverity.Error, "安全门打开");
            events.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(new AgingRunUpdatedEvent(new AgingRunData
            {
                State = AgingEngineState.Faulted,
                Operator = AuthConstants.BuiltInAdmin,
                Message = "轴报警",
            }));

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
                "operator",
                "账号",
                "登录",
                "用户名或密码错误。",
                Success: false));

            await log.FlushAsync();
            var entries = log.Query(new AuditQuery()).Entries;
            Assert.Contains(entries, entry => entry.Action == "登录" && !entry.Success && entry.User == AuthConstants.BuiltInAdmin);
            Assert.Contains(entries, entry => entry.Action == "登录" && entry.Success);
            Assert.Contains(entries, entry => entry.Action == "登出");
            Assert.Contains(entries, entry => entry.Action == "免密登录" && (entry.Detail ?? "").Contains("快捷键", StringComparison.Ordinal));
            Assert.Contains(entries, entry => (entry.Detail ?? "").Contains("签名", StringComparison.Ordinal));
            Assert.Contains(entries, entry => entry.Action == "账号文件校验" && entry.User == AuditUsers.System);
            var raised = Assert.Single(entries, entry => entry.Action == "告警产生");
            Assert.Equal("[错误] 安全门打开", raised.Detail);
            Assert.False(raised.Success);
            Assert.Equal(AuditUsers.System, raised.User);
            Assert.Contains(entries, entry => entry.Action == "老化故障结束" && entry.Detail == "轴报警" && !entry.Success);
            Assert.Contains(entries, entry => entry.User == "operator" && entry.Action == "登录" && !entry.Success);
            Assert.DoesNotContain(alarms.Active, alarm => alarm.Message.Contains("签名", StringComparison.Ordinal)
                || alarm.Message.Contains("账号文件", StringComparison.Ordinal));
            Assert.True(alarms.IsActive(AlarmCode.SafetyDoorOpen));
        }
        finally
        {
            await orchestrator.StopAsync();
        }

        var before = log.Query(new AuditQuery()).Entries.Count;
        events.GetEvent<PubSubEvent<AuthAuditEvent>>().Publish(new AuthAuditEvent(
            "stopped",
            "账号",
            "登录",
            "should-not-record",
            Success: false));
        Assert.Equal(before, log.Query(new AuditQuery()).Entries.Count);
        Assert.Same(glue, container.Resolve<AuditGlue>());

        CleanupProgramData();
    }

    [Fact]
    public async Task Composition_resolves_glue_and_auth_publishes_through_the_event_aggregator()
    {
        CleanupProgramData();
        var container = LoadModules(out var orchestrator);
        var auth = container.Resolve<IAuthService>();
        var log = container.Resolve<IOperationLog>();
        var alarms = container.Resolve<IAlarmService>();

        await orchestrator.StartAsync();
        try
        {
            var failed = await auth.LoginAsync(AuthConstants.BuiltInAdmin, "wrong-password");
            var login = await auth.LoginAsync(AuthConstants.BuiltInAdmin, AuthConstants.DefaultAdminPassword);
            await auth.LogoutAsync();
            var shortcut = await auth.LoginWithoutPasswordAsync();

            Assert.False(failed.Success);
            Assert.True(login.Success);
            Assert.True(shortcut.Success);

            await log.FlushAsync();
            var entries = log.Query(new AuditQuery()).Entries;
            Assert.Contains(entries, entry => entry.Action == "登录" && !entry.Success);
            Assert.Contains(entries, entry => entry.Action == "登录" && entry.Success);
            Assert.Contains(entries, entry => entry.Action == "登出");
            Assert.Contains(entries, entry => entry.Action == "免密登录");
            Assert.Empty(alarms.Active);
        }
        finally
        {
            await orchestrator.StopAsync();
            CleanupProgramData();
        }
    }

    private static DryIocPrismContainer LoadModules(out BackgroundServiceOrchestrator orchestrator)
    {
        var container = new DryIocPrismContainer();
        orchestrator = new BackgroundServiceOrchestrator();
        container.RegisterInstance(orchestrator);
        container.RegisterInstance<IBackgroundServiceRegistry>(orchestrator);
        foreach (var moduleType in AppModuleCatalog.ModuleTypes)
        {
            var module = (IModule)container.Resolve(moduleType);
            module.RegisterTypes(container);
            module.OnInitialized(container);
        }

        return container;
    }

    private static void CleanupProgramData()
    {
        var data = AppPaths.Combine(AppContext.BaseDirectory, AppPaths.DataDirectory);
        if (Directory.Exists(data))
        {
            Directory.Delete(data, recursive: true);
        }
    }
}
