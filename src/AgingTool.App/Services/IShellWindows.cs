namespace AgingTool.App.Services;

/// <summary>Shows or hides the login and main windows without leaking WPF types into tests.</summary>
public interface IShellWindows
{
    bool IsMainVisible { get; }

    bool IsLoginVisible { get; }

    void ShowLogin();

    void HideLogin();

    void ShowMain();

    void HideMain();

    void Shutdown();
}
