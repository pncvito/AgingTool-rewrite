using AgingTool.Shared.Contracts.Motion;
using Prism.Ioc;
using Prism.Modularity;

namespace AgingTool.Modules.Motion;

public sealed class MotionModule : IModule
{
    public void RegisterTypes(IContainerRegistry containerRegistry)
    {
        containerRegistry.RegisterSingleton(
            typeof(IMotionAdapter),
            static _ => MotionAdapterFactory.Create(AppContext.BaseDirectory));
        // T16b 并行实现 IAxisTravelStore。这里继续登记占位，避免和软行程存储抢注册。
        containerRegistry.RegisterSingleton<IAxisTravelStore, AxisTravelStore>();
    }

    public void OnInitialized(IContainerProvider containerProvider)
    {
    }
}

/// <summary>组合根占位。软行程读写由 T16b 实现；在此之前调用会抛出 <see cref="NotImplementedException"/>。</summary>
public sealed class AxisTravelStore : IAxisTravelStore
{
    public IReadOnlyDictionary<string, AxisTravel> Load() => throw Pending();

    public Task<AgingTool.Shared.Contracts.OperationResult> SaveAxisAsync(
        string axisName,
        AxisTravel travel,
        CancellationToken cancellationToken = default) =>
        throw Pending();

    private static NotImplementedException Pending() => new("IAxisTravelStore 的业务实现尚未接入。");
}
