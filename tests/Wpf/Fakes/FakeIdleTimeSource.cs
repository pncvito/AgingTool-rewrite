using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeIdleTimeSource : IIdleTimeSource
{
    public TimeSpan Idle { get; set; }

    public TimeSpan GetIdleTime() => Idle;
}
