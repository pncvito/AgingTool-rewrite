using AgingTool.Shared.Contracts.Aging;
using AgingTool.Shared.Contracts.Audit;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Services;

/// <summary>
/// Confirms exit or switch-user while aging is running, stops the engine with wrap-up,
/// and intercepts Windows shutdown/logoff (SPEC FR-14, AC-14.2, AC-14.3).
/// </summary>
public sealed class ExitProtection : IExitProtection
{
    internal static readonly TimeSpan HomingStopWait = TimeSpan.FromSeconds(AgingLimits.HomeTimeoutSeconds);

    private readonly IAgingEngine _engine;
    private readonly IMachineBusyProbe _busy;
    private readonly IDialogs _dialogs;
    private readonly IOperationLog? _operationLog;
    private readonly IAuthService? _auth;
    private readonly TimeProvider _clock;
    private bool _stopping;

    public ExitProtection(
        IAgingEngine engine,
        IMachineBusyProbe busy,
        IDialogs dialogs,
        IOperationLog? operationLog = null,
        IAuthService? auth = null,
        TimeProvider? clock = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _busy = busy ?? throw new ArgumentNullException(nameof(busy));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _operationLog = operationLog;
        _auth = auth;
        _clock = clock ?? TimeProvider.System;
    }

    public bool IsAgingInProgress => _busy.IsAgingInProgress;

    public bool NeedsStopBeforeExit => _busy.IsAgingInProgress || _busy.IsHoming;

    public string? LastSessionEndReason { get; private set; }

    public Task<bool> ConfirmAndStopForExitAsync() =>
        ConfirmAndStopAsync(ExitProtectionCopy.ExitConfirm, ExitProtectionCopy.StopFailedPrefix);

    public Task<bool> ConfirmAndStopForSwitchUserAsync() =>
        ConfirmAndStopAsync(ExitProtectionCopy.SwitchUserConfirm, ExitProtectionCopy.SwitchStopFailedPrefix);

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

    private async Task<bool> ConfirmAndStopAsync(string confirmMessage, string stopFailedPrefix)
    {
        if (_stopping)
        {
            return false;
        }

        if (!_busy.IsAgingInProgress)
        {
            if (_busy.IsHoming)
            {
                return await StopHomingAsync(stopFailedPrefix).ConfigureAwait(true);
            }

            return true;
        }

        if (!_dialogs.Confirm(confirmMessage))
        {
            return false;
        }

        return await StopAgingAsync(stopFailedPrefix).ConfigureAwait(true);
    }

    private async Task<bool> StopAgingAsync(string stopFailedPrefix)
    {
        _stopping = true;
        try
        {
            var stopped = await _engine.StopAsync().ConfigureAwait(true);
            if (!stopped.Success && _busy.IsAgingInProgress)
            {
                _dialogs.Inform(stopFailedPrefix + (string.IsNullOrWhiteSpace(stopped.Message)
                    ? "停止老化失败。"
                    : stopped.Message));
                return false;
            }

            if (_busy.IsAgingInProgress)
            {
                _dialogs.Inform(stopFailedPrefix + "老化仍在运行。");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialogs.Inform(stopFailedPrefix + ex.Message);
            return false;
        }
        finally
        {
            _stopping = false;
        }
    }

    private async Task<bool> StopHomingAsync(string stopFailedPrefix)
    {
        _stopping = true;
        try
        {
            await _engine.StopAsync().ConfigureAwait(true);
            var started = _clock.GetUtcNow();
            while (_engine.IsHoming)
            {
                if (_clock.GetUtcNow() - started >= HomingStopWait)
                {
                    _dialogs.Inform(stopFailedPrefix + "回零未能在超时前停止。");
                    return false;
                }

                await Task.Delay(AgingLimits.HomePollInterval).ConfigureAwait(true);
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialogs.Inform(stopFailedPrefix + ex.Message);
            return false;
        }
        finally
        {
            _stopping = false;
        }
    }
}
