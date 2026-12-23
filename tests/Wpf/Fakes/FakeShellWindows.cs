using AgingTool.App.Services;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeShellWindows : IShellWindows
{
    public bool IsMainVisible { get; private set; }

    public bool IsLoginVisible { get; private set; }

    public bool ShutdownCalled { get; private set; }

    public bool LoginClosed { get; private set; }

    public event Action? MainWindowClosed;

    public void ShowLogin()
    {
        IsLoginVisible = true;
        IsMainVisible = false;
        LoginClosed = false;
    }

    public void HideLogin() => IsLoginVisible = false;

    public void CloseLogin()
    {
        IsLoginVisible = false;
        LoginClosed = true;
    }

    public void ShowMain()
    {
        IsMainVisible = true;
        IsLoginVisible = false;
    }

    public void HideMain() => IsMainVisible = false;

    public void CloseMain()
    {
        IsMainVisible = false;
        MainWindowClosed?.Invoke();
    }

    public void Shutdown() => ShutdownCalled = true;
}
