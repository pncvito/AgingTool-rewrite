using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeVisibleDialogProbe : IVisibleDialogProbe
{
    public bool Visible { get; set; }

    public bool HasVisibleDialog() => Visible;
}
