namespace AgingTool.Shared.Contracts.Motion;

/// <summary>减速停之后无法确认轴已经停稳。</summary>
public sealed class AxisStopUnconfirmedException : Exception
{
    public AxisStopUnconfirmedException(string axisName)
        : this(axisName, $"Axis '{axisName}' did not confirm a stop.")
    {
    }

    public AxisStopUnconfirmedException(string axisName, string message)
        : base(message)
    {
        AxisName = axisName;
    }

    public AxisStopUnconfirmedException(string axisName, string message, Exception innerException)
        : base(message, innerException)
    {
        AxisName = axisName;
    }

    public string AxisName { get; }
}
