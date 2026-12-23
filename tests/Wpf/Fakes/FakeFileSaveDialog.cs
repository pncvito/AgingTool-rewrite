using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeFileSaveDialog : IFileSaveDialog
{
    public string? NextPath { get; set; }

    public string? LastTitle { get; private set; }

    public string? LastDefaultFileName { get; private set; }

    public string? LastFilter { get; private set; }

    public int Calls { get; private set; }

    public string? PickSavePath(string title, string defaultFileName, string filter)
    {
        Calls++;
        LastTitle = title;
        LastDefaultFileName = defaultFileName;
        LastFilter = filter;
        return NextPath;
    }
}
