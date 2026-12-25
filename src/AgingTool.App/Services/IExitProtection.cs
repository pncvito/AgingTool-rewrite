namespace AgingTool.App.Services;

/// <summary>Exit, switch-user, and Windows session-end protection (SPEC FR-14, AC-14.2, AC-14.3).</summary>
public interface IExitProtection
{
    bool IsAgingInProgress { get; }

    /// <summary>True when exit must stop aging or homing before the process ends.</summary>
    bool NeedsStopBeforeExit { get; }

    /// <summary>Last session-end interception reason, or null when the last evaluation allowed shutdown.</summary>
    string? LastSessionEndReason { get; }

    /// <summary>
    /// When aging is running, asks for confirmation (default No) and stops aging with wrap-up.
    /// Returns false when the user declines or stop fails; the caller must keep the window open.
    /// </summary>
    Task<bool> ConfirmAndStopForExitAsync();

    /// <summary>
    /// When aging is running, asks for confirmation (default No) and stops aging with wrap-up.
    /// Returns false when the user declines or stop fails; the caller must stay signed in.
    /// Idle switch-user confirmation stays with <see cref="ISessionCoordinator"/>.
    /// </summary>
    Task<bool> ConfirmAndStopForSwitchUserAsync();

    /// <summary>
    /// Intercepts Windows shutdown or logoff while aging, board reset, homing, or travel search
    /// is in progress. Records the audit entry and stores the Chinese reason.
    /// Does not show a modal dialog: the system shutdown flow is waiting for this reply.
    /// </summary>
    bool TryCancelSessionEnding();

    /// <summary>
    /// Shows the last session-end reason. Call after SessionEnding returns, not while it is handling the system message.
    /// </summary>
    void ShowSessionEndNotice();
}
