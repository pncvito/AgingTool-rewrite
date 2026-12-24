using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Services;

/// <summary>Login, logout, switch-user, idle-lock, and exit window transitions.</summary>
public interface ISessionCoordinator
{
    bool CanEnterMainWindow { get; }

    void Start();

    Task CompleteLoginAsync(LoginResult result);

    Task SwitchUserAsync();

    Task LockDueToIdleAsync();

    void CancelLogin();

    void StopIdleLock();

    /// <summary>
    /// True when the main or login window may close immediately.
    /// False when aging is running and the close must be confirmed first (SPEC FR-14).
    /// </summary>
    bool CanCloseImmediately();

    /// <summary>
    /// Confirms and stops aging when needed, then closes the shell and shuts down.
    /// Returns false when the user declines or stop fails.
    /// </summary>
    Task<bool> RequestExitAsync();

    /// <summary>True after <see cref="RequestExitAsync"/> has approved closing the windows.</summary>
    bool ExitApproved { get; }
}
