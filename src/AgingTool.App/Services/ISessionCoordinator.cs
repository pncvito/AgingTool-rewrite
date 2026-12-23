using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Services;

/// <summary>Login, logout, switch-user, and idle-lock window transitions.</summary>
public interface ISessionCoordinator
{
    bool CanEnterMainWindow { get; }

    void Start();

    Task CompleteLoginAsync(LoginResult result);

    Task SwitchUserAsync();

    Task LockDueToIdleAsync();

    void CancelLogin();

    void StopIdleLock();
}
