using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Events;
using Prism.Events;

namespace AgingTool.Tests.Unit;

public class EventAggregatorSampleTests
{
    [Fact]
    public void Real_event_aggregator_delivers_on_the_publisher_thread()
    {
        var aggregator = new EventAggregator();
        var publisherThread = Environment.CurrentManagedThreadId;
        int? receivedOn = null;
        AgingRunUpdatedEvent? received = null;
        var subscription = aggregator.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Subscribe(
            payload =>
            {
                received = payload;
                receivedOn = Environment.CurrentManagedThreadId;
            },
            ThreadOption.PublisherThread,
            keepSubscriberReferenceAlive: true);

        var published = new AgingRunUpdatedEvent(new AgingRunData
        {
            State = AgingEngineState.Idle,
            Operator = "unit",
        });
        aggregator.GetEvent<PubSubEvent<AgingRunUpdatedEvent>>().Publish(published);

        Assert.Same(published, received);
        Assert.Equal(publisherThread, receivedOn);
        subscription.Dispose();
    }
}
