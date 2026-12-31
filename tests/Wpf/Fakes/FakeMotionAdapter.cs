using AgingTool.Shared.Contracts;
using AgingTool.Shared.Contracts.Motion;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeMotionAdapter : IMotionAdapter
{
    private readonly List<AxisStatus> _statuses = [];
    private readonly List<CylinderStatus> _cylinders = [];
    private readonly List<IoSample> _inputs = [];
    private readonly List<IoSample> _outputs = [];

    public MotionConnectionState ConnectionState { get; set; } = MotionConnectionState.Disconnected;

    public bool IsConnected => ConnectionState == MotionConnectionState.Connected;

    public string? LastError { get; set; }

    public string? SafetyConfigWarning { get; set; }

    public MotionConfigProjection Config { get; set; } = new();

    public MotionConfigProjection LoadedConfig => Config;

    public bool AutoOpen { get; set; } = true;

    public int ReadAxisStatusCalls { get; private set; }

    public int ReadCylinderStatusCalls { get; private set; }

    public int ReadDigitalInputCalls { get; private set; }

    public int ReadDigitalOutputCalls { get; private set; }

    public TaskCompletionSource? ReadHold { get; set; }

    public int ConcurrentReads;

    public int MaxConcurrentReads;

    public event Action<MotionConnectionState>? ConnectionStateChanged;

    public int ConnectCalls { get; private set; }

    public int DisconnectCalls { get; private set; }

    public int EmergencyStopCalls { get; private set; }

    public int ResetCalls { get; private set; }

    public int CancelConnectCalls { get; private set; }

    public TaskCompletionSource? ConnectHold { get; set; }

    public TaskCompletionSource? ResetHold { get; set; }

    public void Connect()
    {
        SetConnectionState(MotionConnectionState.Connected);
    }

    public void SetConnectionState(MotionConnectionState state)
    {
        ConnectionState = state;
        ConnectionStateChanged?.Invoke(state);
    }

    public void SetAxes(params AxisStatus[] statuses)
    {
        _statuses.Clear();
        _statuses.AddRange(statuses);
    }

    public void SetCylinders(params CylinderStatus[] statuses)
    {
        _cylinders.Clear();
        _cylinders.AddRange(statuses);
    }

    public void SetInputs(params IoSample[] samples)
    {
        _inputs.Clear();
        _inputs.AddRange(samples);
    }

    public void SetOutputs(params IoSample[] samples)
    {
        _outputs.Clear();
        _outputs.AddRange(samples);
    }

    public async Task<OperationResult> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ConnectCalls++;
        SetConnectionState(MotionConnectionState.Connecting);
        if (ConnectHold is not null)
        {
            await ConnectHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        Connect();
        return OperationResult.Ok();
    }

    public void CancelConnect()
    {
        CancelConnectCalls++;
        ConnectHold?.TrySetCanceled();
        if (ConnectionState == MotionConnectionState.Connecting)
        {
            SetConnectionState(MotionConnectionState.Disconnected);
        }
    }

    public Task<OperationResult> DisconnectAsync(CancellationToken cancellationToken = default)
    {
        DisconnectCalls++;
        ConnectionState = MotionConnectionState.Disconnected;
        ConnectionStateChanged?.Invoke(ConnectionState);
        return Task.FromResult(OperationResult.Ok());
    }

    public async Task<OperationResult> ResetAsync(CancellationToken cancellationToken = default)
    {
        ResetCalls++;
        if (ConnectionState != MotionConnectionState.Connected)
        {
            return OperationResult.Fail("未连接，不能复位。");
        }

        SetConnectionState(MotionConnectionState.Resetting);
        if (Busy is not null)
        {
            Busy.BoardResetting = true;
        }

        try
        {
            if (ResetHold is not null)
            {
                await ResetHold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            SetConnectionState(MotionConnectionState.Connected);
            return OperationResult.Ok();
        }
        catch (OperationCanceledException)
        {
            SetConnectionState(MotionConnectionState.Disconnected);
            throw;
        }
        finally
        {
            if (Busy is not null)
            {
                Busy.BoardResetting = false;
            }
        }
    }

    public int CancelResetCalls { get; private set; }

    public bool AllowCancelReset { get; set; } = true;

    public FakeMachineBusyProbe? Busy { get; set; }

    public void CancelReset()
    {
        CancelResetCalls++;
        if (!AllowCancelReset)
        {
            return;
        }

        ResetHold?.TrySetCanceled();
        if (ConnectionState == MotionConnectionState.Resetting)
        {
            ConnectionState = MotionConnectionState.Disconnected;
            ConnectionStateChanged?.Invoke(ConnectionState);
        }

        if (Busy is not null)
        {
            Busy.BoardResetting = false;
        }
    }

    public void PulseHeartbeat()
    {
    }

    public AxisStatus? GetAxisStatus(string axisName) =>
        _statuses.FirstOrDefault(status => string.Equals(status.Name, axisName, StringComparison.Ordinal));

    public IReadOnlyList<AxisStatus> ReadAxisStatuses()
    {
        var now = Interlocked.Increment(ref ConcurrentReads);
        try
        {
            if (now > MaxConcurrentReads)
            {
                MaxConcurrentReads = now;
            }

            ReadAxisStatusCalls++;
            ReadHold?.Task.GetAwaiter().GetResult();
            return [.. _statuses];
        }
        finally
        {
            Interlocked.Decrement(ref ConcurrentReads);
        }
    }

    public string? GetAxisError(string axisName) => GetAxisStatus(axisName)?.Error;

    public Task<OperationResult> ClearAxisAlarmAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> EnableAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> HomeAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> HomeAxesAsync(
        IReadOnlyList<string> axisNames,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> HomeGroupAsync(string axisGroup, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public bool IsAxisHomed(string axisName) => GetAxisStatus(axisName)?.IsHomed == true;

    public Task<OperationResult> ClearAxisPosition(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> SetAxisZeroAsync(
        string axisName,
        bool persistAxisJson,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public List<(string AxisName, double Position, string SpeedName, bool WaitForInPosition)> MoveAbsoluteCalls { get; } = [];

    public OperationResult NextMoveAbsoluteResult { get; set; } = OperationResult.Ok();

    public Task<OperationResult> MoveAbsoluteAsync(
        string axisName,
        double position,
        string speedName,
        bool waitForInPosition,
        CancellationToken cancellationToken = default)
    {
        MoveAbsoluteCalls.Add((axisName, position, speedName, waitForInPosition));
        return Task.FromResult(NextMoveAbsoluteResult);
    }

    public Task<OperationResult> MoveAbsoluteAtVelocityAsync(
        string axisName,
        double position,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> MoveRelativeAtVelocityAsync(
        string axisName,
        double distance,
        double velocity,
        bool waitForInPosition,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> JogAsync(
        string axisName,
        JogDirection direction,
        double velocity,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> StopAxisAsync(string axisName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> StopAllAxesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> EmergencyStopAllAsync(CancellationToken cancellationToken = default)
    {
        EmergencyStopCalls++;
        return Task.FromResult(OperationResult.Ok());
    }

    public CylinderStatus? GetCylinderStatus(string cylinderName) =>
        _cylinders.FirstOrDefault(status => string.Equals(status.Name, cylinderName, StringComparison.Ordinal));

    public IReadOnlyList<CylinderStatus> ReadCylinderStatuses()
    {
        ReadCylinderStatusCalls++;
        return [.. _cylinders];
    }

    public string? GetCylinderError(string cylinderName) => null;

    public Task<OperationResult> CylinderExtendAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> CylinderRetractAsync(
        string cylinderName,
        bool waitForSensor,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> CylinderActAsync(string cylinderName, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> CylindersOff(CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public Task<OperationResult> SearchLimitAsync(
        string axisName,
        double safetyDistance,
        double maxTravel,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());

    public SafetySample ReadSafetySample() => new() { InputsComplete = true };

    public bool? ReadDi(string name) => false;

    public bool? ReadDo(string name) => false;

    public IReadOnlyList<IoSample> ReadDigitalInputs()
    {
        ReadDigitalInputCalls++;
        return [.. _inputs];
    }

    public IReadOnlyList<IoSample> ReadDigitalOutputs()
    {
        ReadDigitalOutputCalls++;
        return [.. _outputs];
    }

    public Task<OperationResult> WriteDoAsync(string name, bool value, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperationResult.Ok());
}
