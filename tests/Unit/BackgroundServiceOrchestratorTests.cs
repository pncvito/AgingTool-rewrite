using AgingTool.Shared.Kernel;

namespace AgingTool.Tests.Unit;

public class BackgroundServiceOrchestratorTests
{
    [Fact]
    public async Task StartAsync_starts_in_registration_order_and_StopAsync_stops_in_reverse()
    {
        var log = new List<string>();
        var orchestrator = new BackgroundServiceOrchestrator();
        var first = new Probe("audit", log);
        var second = new Probe("history", log);
        var third = new Probe("other", log);
        orchestrator.Register(first);
        orchestrator.Register(second);
        orchestrator.Register(third);

        Assert.Equal([first, second, third], orchestrator.Services);

        await orchestrator.StartAsync();
        var alreadyStarted = await Assert.ThrowsAsync<InvalidOperationException>(() => orchestrator.StartAsync());
        Assert.Contains("已经启动", alreadyStarted.Message, StringComparison.Ordinal);
        await orchestrator.StopAsync();
        await orchestrator.StopAsync();

        Assert.Equal(
            ["audit:start", "history:start", "other:start", "other:stop", "history:stop", "audit:stop"],
            log);
    }

    [Fact]
    public async Task StartAsync_when_a_service_fails_stops_started_services_in_reverse_and_skips_the_rest()
    {
        var log = new List<string>();
        var orchestrator = new BackgroundServiceOrchestrator();
        orchestrator.Register(new Probe("audit", log));
        orchestrator.Register(new Probe("history", log) { FailStart = true });
        orchestrator.Register(new Probe("other", log));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => orchestrator.StartAsync());

        Assert.Equal("history", exception.Message);
        Assert.Equal(["audit:start", "history:start", "audit:stop"], log);

        await orchestrator.StopAsync();
        Assert.Equal(["audit:start", "history:start", "audit:stop"], log);
    }

    [Fact]
    public async Task StartAsync_when_the_first_service_fails_does_not_start_or_stop_later_services()
    {
        var log = new List<string>();
        var orchestrator = new BackgroundServiceOrchestrator();
        orchestrator.Register(new Probe("audit", log) { FailStart = true });
        orchestrator.Register(new Probe("history", log));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => orchestrator.StartAsync());

        Assert.Equal("audit", exception.Message);
        Assert.Equal(["audit:start"], log);
    }

    [Fact]
    public async Task StartAsync_when_rollback_stop_fails_still_stops_the_others_and_keeps_the_failed_one_running()
    {
        var log = new List<string>();
        var orchestrator = new BackgroundServiceOrchestrator();
        orchestrator.Register(new Probe("audit", log));
        orchestrator.Register(new Probe("history", log) { FailStopCount = 1 });
        orchestrator.Register(new Probe("other", log) { FailStart = true });

        var exception = await Assert.ThrowsAsync<AggregateException>(() => orchestrator.StartAsync());

        Assert.Equal(2, exception.InnerExceptions.Count);
        Assert.Equal("other", exception.InnerExceptions[0].Message);
        Assert.Equal("history:stop", exception.InnerExceptions[1].Message);
        Assert.Equal(
            ["audit:start", "history:start", "other:start", "history:stop", "audit:stop"],
            log);

        await orchestrator.StopAsync();
        Assert.Equal(
            ["audit:start", "history:start", "other:start", "history:stop", "audit:stop", "history:stop"],
            log);
    }

    [Fact]
    public async Task StopAsync_when_one_service_fails_continues_in_reverse_and_retries_that_service()
    {
        var log = new List<string>();
        var orchestrator = new BackgroundServiceOrchestrator();
        orchestrator.Register(new Probe("audit", log));
        orchestrator.Register(new Probe("history", log) { FailStopCount = 1 });
        orchestrator.Register(new Probe("other", log));
        await orchestrator.StartAsync();

        var exception = await Assert.ThrowsAsync<AggregateException>(() => orchestrator.StopAsync());

        Assert.Equal("history:stop", Assert.Single(exception.InnerExceptions).Message);
        Assert.Equal(
            ["audit:start", "history:start", "other:start", "other:stop", "history:stop", "audit:stop"],
            log);

        await orchestrator.StopAsync();
        Assert.Equal(
            [
                "audit:start",
                "history:start",
                "other:start",
                "other:stop",
                "history:stop",
                "audit:stop",
                "history:stop",
            ],
            log);
    }

    [Fact]
    public async Task Register_rejects_null_duplicates_and_registration_after_start()
    {
        var log = new List<string>();
        var orchestrator = new BackgroundServiceOrchestrator();
        var service = new Probe("audit", log);

        Assert.Throws<ArgumentNullException>(() => orchestrator.Register(null!));
        orchestrator.Register(service);
        Assert.Throws<InvalidOperationException>(() => orchestrator.Register(service));

        await orchestrator.StartAsync();
        Assert.Throws<InvalidOperationException>(() => orchestrator.Register(new Probe("history", log)));
        await orchestrator.StopAsync();
    }

    private sealed class Probe : IBackgroundService
    {
        private readonly List<string> _log;

        public Probe(string name, List<string> log)
        {
            Name = name;
            _log = log;
        }

        public string Name { get; }

        public bool FailStart { get; init; }

        public int FailStopCount { get; set; }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            _log.Add(Name + ":start");
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailStart)
            {
                throw new InvalidOperationException(Name);
            }
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            _log.Add(Name + ":stop");
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (FailStopCount > 0)
            {
                FailStopCount--;
                throw new InvalidOperationException(Name + ":stop");
            }
        }
    }
}
