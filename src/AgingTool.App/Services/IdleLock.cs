using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Services;

/// <summary>
/// Returns engineers and administrators to the login window after 15 minutes of idle input.
/// Operators never lock. An open dialog suppresses the lock and restarts the 15-minute count
/// after it closes (SPEC FR-07, AC-07.*).
/// </summary>
public sealed class IdleLock
{
    private readonly IAuthService _auth;
    private readonly IDialogs _dialogs;
    private readonly IIdleTimeSource _idleTime;
    private readonly IVisibleDialogProbe _visibleDialogs;
    private readonly TimeProvider _clock;
    private readonly Func<Task> _onLock;
    private readonly Action<Action> _dispatch;
    private readonly Action<Exception> _onError;
    private readonly TimeSpan _checkInterval;
    private DateTimeOffset _countFrom;
    private bool _dialogWasOpen;
    private bool _running;
    private bool _locking;
    private CancellationTokenSource? _loop;

    public IdleLock(
        IAuthService auth,
        IDialogs dialogs,
        IIdleTimeSource idleTime,
        IVisibleDialogProbe visibleDialogs,
        Func<Task> onLock,
        TimeProvider? clock = null,
        Action<Action>? dispatch = null,
        Action<Exception>? onError = null,
        TimeSpan? checkInterval = null)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _idleTime = idleTime ?? throw new ArgumentNullException(nameof(idleTime));
        _visibleDialogs = visibleDialogs ?? throw new ArgumentNullException(nameof(visibleDialogs));
        _onLock = onLock ?? throw new ArgumentNullException(nameof(onLock));
        _clock = clock ?? TimeProvider.System;
        _dispatch = dispatch ?? (action => action());
        _onError = onError ?? (ex => System.Diagnostics.Trace.TraceError("IdleLock: " + ex));
        _checkInterval = checkInterval ?? AuthConstants.IdleLockCheckInterval;
        if (_checkInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(checkInterval), "空闲检查间隔必须为正。");
        }

        _countFrom = _clock.GetUtcNow();
    }

    public bool IsRunning => _running;

    public void Start()
    {
        _countFrom = _clock.GetUtcNow();
        _dialogWasOpen = false;
        _running = true;
        _loop?.Cancel();
        _loop = new CancellationTokenSource();
        _ = RunLoopAsync(_loop.Token);
    }

    public void Stop()
    {
        _running = false;
        _loop?.Cancel();
        _loop = null;
    }

    /// <summary>Evaluates idle-lock rules once. Tests call this instead of waiting 30 seconds.</summary>
    public bool ShouldLock()
    {
        if (!_running)
        {
            return false;
        }

        var current = _auth.Current;
        if (current is null || current.Role == UserRole.Operator)
        {
            return false;
        }

        if (IsDialogBlocking())
        {
            _dialogWasOpen = true;
            _countFrom = _clock.GetUtcNow();
            return false;
        }

        if (_dialogWasOpen)
        {
            _dialogWasOpen = false;
            _countFrom = _clock.GetUtcNow();
            return false;
        }

        var idle = EffectiveIdle();
        return idle >= AuthConstants.IdleLockAfter;
    }

    public async Task CheckAsync()
    {
        if (_locking)
        {
            return;
        }

        var shouldLock = false;
        await DispatchAsync(() => shouldLock = ShouldLock()).ConfigureAwait(false);
        if (!shouldLock)
        {
            return;
        }

        _locking = true;
        try
        {
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _dispatch(() =>
            {
                _ = InvokeLockAsync(completed);
            });
            await completed.Task.ConfigureAwait(false);
        }
        finally
        {
            _locking = false;
        }
    }

    private Task DispatchAsync(Action action)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _dispatch(() =>
            {
                try
                {
                    action();
                    completed.TrySetResult();
                }
                catch (Exception ex)
                {
                    completed.TrySetException(ex);
                }
            });
        }
        catch (Exception ex)
        {
            completed.TrySetException(ex);
        }

        return completed.Task;
    }

    private async Task InvokeLockAsync(TaskCompletionSource completed)
    {
        try
        {
            await _onLock().ConfigureAwait(true);
            completed.TrySetResult();
        }
        catch (Exception ex)
        {
            completed.TrySetException(ex);
        }
    }

    private bool IsDialogBlocking() => _dialogs.IsOpen || _visibleDialogs.HasVisibleDialog();

    private TimeSpan EffectiveIdle()
    {
        var sinceReset = _clock.GetUtcNow() - _countFrom;
        var systemIdle = _idleTime.GetIdleTime();
        return sinceReset < systemIdle ? sinceReset : systemIdle;
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(_checkInterval);
            while (_running && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await CheckAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // A probe or dispatcher fault must not permanently disable idle locking.
                    _onError(ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stop() cancels the loop.
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }
}
