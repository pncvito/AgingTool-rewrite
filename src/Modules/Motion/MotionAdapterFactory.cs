using AgingTool.Shared.Contracts.Motion;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.Modules.Motion;

internal static class MotionAdapterFactory
{
    public static IMotionAdapter Create(string programDirectory) =>
        Create(programDirectory, new NativeLeadshineDriverFactory(), TimeProvider.System, DelayAsync);

    internal static IMotionAdapter Create(
        string programDirectory,
        ILeadshineDriverFactory drivers,
        TimeProvider clock,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(programDirectory);
        ArgumentNullException.ThrowIfNull(drivers);

        var location = HardwareConfigLocation.Resolve(programDirectory);
        if (!location.IsValid)
        {
            return new UnavailableMotionAdapter(location.Error ?? "Data/hardware.json 无效，不使用缺省真机目录。");
        }

        var loaded = HardwareConfigReader.Load(location.Directory);
        if (!loaded.Success || loaded.Config is null)
        {
            return new UnavailableMotionAdapter(loaded.Error ?? "硬件配置不可用。");
        }

        if (!drivers.CanLoad(loaded.Config.CardKind, out var driverError))
        {
            return new UnavailableMotionAdapter(driverError);
        }

        return new LeadshineMotionAdapter(loaded.Config, drivers.Create(loaded.Config.CardKind), clock, delay);
    }

    private static Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, cancellationToken);
}
