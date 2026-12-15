using AgingTool.Shared.Contracts.Aging;
using NSubstitute;

namespace AgingTool.Tests.Unit;

public class NSubstituteSampleTests
{
    [Fact]
    public void Contract_interfaces_can_be_substituted_without_CommunityToolkit()
    {
        var engine = Substitute.For<IAgingEngine>();
        engine.State.Returns(AgingEngineState.Paused);

        Assert.Equal(AgingEngineState.Paused, engine.State);
    }
}
