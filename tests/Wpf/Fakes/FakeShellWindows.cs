using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeShellWindows : IShellWindows
{
    public bool IsMainVisible { get; private set; }

    public bool IsLoginVisible { get; private set; }

    public bool ShutdownCalled { get; private set; }

    public void ShowLogin()
    {
        IsLoginVisible = true;
        IsMainVisible = false;
    }

    public void HideLogin() => IsLoginVisible = false;

    public void ShowMain()
    {
        IsMainVisible = true;
        IsLoginVisible = false;
    }

    public void HideMain() => IsMainVisible = false;

    public void Shutdown() => ShutdownCalled = true;
}
