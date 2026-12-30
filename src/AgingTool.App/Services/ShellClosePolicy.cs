namespace AgingTool.App.Services;

/// <summary>Decides whether a main-window or login-window close may proceed.</summary>
public static class ShellClosePolicy
{
    /// <summary>
    /// Returns true when the close must be cancelled.
    /// A second close during wrap-up is cancelled unless exit was already approved.
    /// Hide-for-switch-user and accepted-login closes still proceed.
    /// </summary>
    public static bool ShouldCancelClose(
        bool hidingOrAccepted,
        bool exitApproved,
        bool exitCloseInProgress,
        bool canCloseImmediately)
    {
        if (hidingOrAccepted || exitApproved)
        {
            return false;
        }

        if (exitCloseInProgress)
        {
            return true;
        }

        return !canCloseImmediately;
    }
}
