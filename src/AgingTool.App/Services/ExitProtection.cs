using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;
using AgingTool.Shared.Contracts.Debug;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.App.Services;

/// <summary>
/// Confirms exit while aging, board reset, homing, or travel search is in progress,
/// stops those operations, and intercepts Windows shutdown/logoff (SPEC FR-14).
/// Switch user does not stop aging; closing the login window does.
/// </summary>
public sealed class ExitProtection : IExitProtection
{
    internal static readonly TimeSpan MotionStopWait = TimeSpan.FromSeconds(AgingLimits.HomeTimeoutSeconds);

    internal static readonly TimeSpan ResetStopWait = TimeSpan.FromSeconds(50);

    private readonly IAgingEngine _engine;
    private readonly IMachineBusyProbe _busy;
    private readonly IDialogs _dialogs;
    private readonly IDebugService? _debug;
    private readonly IMotionAdapter? _motion;
    private readonly HardwareConnectionService? _hardware;
    private readonly IOperationLog? _operationLog;
    private readonly IAuthService? _auth;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _motionStopWait;
    private readonly TimeSpan _resetStopWait;
    private bool _stopping;

    public ExitProtection(
        IAgingEngine engine,
        IMachineBusyProbe busy,
        IDialogs dialogs,
        IOperationLog? operationLog = null,
        IAuthService? auth = null,
        TimeProvider? clock = null,
        IDebugService? debug = null,
        IMotionAdapter? motion = null,
        TimeSpan? motionStopWait = null,
        TimeSpan? resetStopWait = null,
        HardwareConnectionService? hardware = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _busy = busy ?? throw new ArgumentNullException(nameof(busy));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _operationLog = operationLog;
        _auth = auth;
        _clock = clock ?? TimeProvider.System;
        _debug = debug;
        _motion = motion;
        _hardware = hardware;
        _motionStopWait = motionStopWait ?? MotionStopWait;
        _resetStopWait = resetStopWait ?? ResetStopWait;
    }

    public bool IsAgingInProgress => _busy.IsAgingInProgress;

    public bool NeedsStopBeforeExit =>
        _busy.IsAgingInProgress || _busy.IsBoardResetting || _busy.IsHoming || _busy.IsFindingTravel;

    public string? LastSessionEndReason { get; private set; }

    public Task<bool> ConfirmAndStopForExitAsync() => ConfirmAndStopAsync();

    public bool TryCancelSessionEnding()
    {
        LastSessionEndReason = null;
        if (!TryGetSessionEndBlockReason(out var reason))
        {
            return false;
        }

        LastSessionEndReason = reason;
        _operationLog?.Record(new OperationLogWrite
        {
            Category = ExitProtectionCopy.SessionEndAuditCategory,
            Action = ExitProtectionCopy.SessionEndAuditAction,
            Detail = reason,
            Success = false,
            UserName = _auth?.Current?.UserName,
        });
        return true;
    }

    public void ShowSessionEndNotice()
    {
        if (string.IsNullOrWhiteSpace(LastSessionEndReason))
        {
            return;
        }

        _dialogs.Inform(LastSessionEndReason);
    }

    internal bool TryGetSessionEndBlockReason(out string reason)
    {
        if (_busy.IsAgingInProgress)
        {
            reason = ExitProtectionCopy.AgingBlocksSessionEnd;
            return true;
        }

        if (_busy.IsBoardResetting)
        {
            reason = ExitProtectionCopy.ResetBlocksSessionEnd;
            return true;
        }

        if (_busy.IsHoming)
        {
            reason = ExitProtectionCopy.HomeBlocksSessionEnd;
            return true;
        }

        if (_busy.IsFindingTravel)
        {
            reason = ExitProtectionCopy.FindTravelBlocksSessionEnd;
            return true;
        }

        reason = "";
        return false;
    }

    private async Task<bool> ConfirmAndStopAsync()
    {
        if (_stopping)
        {
            return false;
        }

        if (_busy.IsAgingInProgress)
        {
            if (!_dialogs.Confirm(ExitProtectionCopy.ExitConfirm))
            {
                return false;
            }

            return await StopAgingAsync().ConfigureAwait(true);
        }

        if (_busy.IsBoardResetting)
        {
            if (!_dialogs.Confirm(ExitProtectionCopy.ResetExitConfirm))
            {
                return false;
            }

            return await StopResetAsync().ConfigureAwait(true);
        }

        if (_busy.IsHoming)
        {
            if (!_dialogs.Confirm(ExitProtectionCopy.HomeExitConfirm))
            {
                return false;
            }

            return await StopHomingAsync().ConfigureAwait(true);
        }

        if (_busy.IsFindingTravel)
        {
            if (!_dialogs.Confirm(ExitProtectionCopy.FindTravelExitConfirm))
            {
                return false;
            }

            return await StopFindTravelAsync().ConfigureAwait(true);
        }

        return true;
    }

    private async Task<bool> StopAgingAsync()
    {
        _stopping = true;
        try
        {
            var stopped = await _engine.StopAsync().ConfigureAwait(true);
            if (!stopped.Success && _busy.IsAgingInProgress)
            {
                _dialogs.Inform(ExitProtectionCopy.StopFailedPrefix + (string.IsNullOrWhiteSpace(stopped.Message)
                    ? "停止老化失败。"
                    : stopped.Message));
                return false;
            }

            if (_busy.IsAgingInProgress)
            {
                _dialogs.Inform(ExitProtectionCopy.StopFailedPrefix + "老化仍在运行。");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialogs.Inform(ExitProtectionCopy.StopFailedPrefix + ex.Message);
            return false;
        }
        finally
        {
            _stopping = false;
        }
    }

    private async Task<bool> StopHomingAsync()
    {
        _stopping = true;
        try
        {
            await StopDebugMotionAsync().ConfigureAwait(true);
            await _engine.StopAsync().ConfigureAwait(true);
            if (await WaitUntilAsync(() => !_busy.IsHoming, _motionStopWait).ConfigureAwait(true))
            {
                return true;
            }

            _dialogs.Inform(ExitProtectionCopy.HomeStopFailed);
            return false;
        }
        catch (Exception ex)
        {
            _dialogs.Inform(ExitProtectionCopy.StopFailedPrefix + ex.Message);
            return false;
        }
        finally
        {
            _stopping = false;
        }
    }

    private async Task<bool> StopFindTravelAsync()
    {
        _stopping = true;
        try
        {
            await StopDebugMotionAsync().ConfigureAwait(true);
            if (await WaitUntilAsync(() => !_busy.IsFindingTravel, _motionStopWait).ConfigureAwait(true))
            {
                return true;
            }

            _dialogs.Inform(ExitProtectionCopy.FindTravelStopFailed);
            return false;
        }
        catch (Exception ex)
        {
            _dialogs.Inform(ExitProtectionCopy.StopFailedPrefix + ex.Message);
            return false;
        }
        finally
        {
            _stopping = false;
        }
    }

    private async Task<bool> StopResetAsync()
    {
        _stopping = true;
        try
        {
            // Cancel the service token first: adapter CancelReset is a no-op until ResetCore
            // stores its CTS, including the gate-taken window and the internal reconnect phase.
            _hardware?.RequestCancelReset();
            _motion?.CancelReset();
            await WaitUntilAsync(() => !_busy.IsBoardResetting, _resetStopWait).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex)
        {
            _dialogs.Inform(ExitProtectionCopy.StopFailedPrefix + ex.Message);
            return false;
        }
        finally
        {
            _stopping = false;
        }
    }

    private async Task StopDebugMotionAsync()
    {
        if (_debug is null)
        {
            return;
        }

        // StopAllMotorsAsync is not permission-gated, so login-window exit can stop
        // debug homing or travel search after the user has already signed out.
        await _debug.StopAllMotorsAsync().ConfigureAwait(true);
    }

    private async Task<bool> WaitUntilAsync(Func<bool> done, TimeSpan timeout)
    {
        var started = _clock.GetUtcNow();
        while (!done())
        {
            if (_clock.GetUtcNow() - started >= timeout)
            {
                return false;
            }

            await Task.Delay(AgingLimits.HomePollInterval).ConfigureAwait(true);
        }

        return true;
    }
}
