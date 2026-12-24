namespace AgingTool.App.Services;

/// <summary>Shows or hides the login and main windows without leaking WPF types into tests.</summary>
public interface IShellWindows
{
    bool IsMainVisible { get; }

    bool IsLoginVisible { get; }

    /// <summary>Raised when the user closes MainWindow. Hide() for switch-user does not raise this.</summary>
    event Action? MainWindowClosed;

    void ShowLogin();

    void HideLogin();

    void ShowMain();

    void HideMain();

    void CloseMain();

    void CloseLogin();

    void Shutdown();
}
