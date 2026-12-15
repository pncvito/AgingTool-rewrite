using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Events;
using AgingTool.Shared.Contracts.Motion;
using AgingTool.Tests.Fakes;
using Prism.Events;

namespace AgingTool.Tests.Integration;

public class FakeMotionEventSampleTests
{
    [Fact(Timeout = 5000)]
    public async Task Fake_motion_homes_the_stand_in_axes_and_a_real_aggregator_delivers_the_run_event()
    {
        var motion = new FakeMotionAdapter(ConfigHardwareFixture.ReadProjection());
        var connected = await motion.ConnectAsync();
        Assert.True(connected.Success, connected.Message);
        Assert.Equal("1045-001", motion.Config.Machine.MachineId);
        Assert.Equal("McBAC632E", motion.Config.Machine.ControllerType);

        foreach (var axis in motion.Config.Axes)
        {
            var homed = await motion.HomeAxisAsync(axis.Name);
            Assert.True(homed.Success, axis.Name);
        }

        Assert.Equal(3, motion.ReadAxisStatuses().Count(status => status.IsHomed));

        var aggregator = new EventAggregator();
        AgingRunUpdatedEvent? received = null;
        var subscription = aggregator.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Subscribe(
            payload => received = payload,
            ThreadOption.PublisherThread,
            keepSubscriberReferenceAlive: true);

        var published = new AgingRunUpdatedEvent(new AgingRunData
        {
            State = AgingEngineState.Running,
            Operator = "integration",
        });
        aggregator.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(published);

        Assert.NotNull(received);
        Assert.Same(published, received);
        Assert.Equal(AgingEngineState.Running, received.Run.State);
        subscription.Dispose();
    }
}
