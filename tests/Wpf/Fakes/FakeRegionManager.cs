using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Prism.Regions;

namespace AgingTool.Tests.Wpf.Fakes;

internal sealed class FakeRegionManager : IRegionManager
{
    public FakeRegionCollection Regions { get; } = new();

    public List<(string Region, string View)> NavigateRequests { get; } = [];

    IRegionCollection IRegionManager.Regions => Regions;

    public IRegionManager CreateRegionManager() => new FakeRegionManager();

    public IRegionManager AddToRegion(string regionName, object view)
    {
        Regions[regionName].Add(view);
        return this;
    }

    public IRegionManager AddToRegion(string regionName, string viewName) =>
        throw new NotSupportedException();

    public IRegionManager RegisterViewWithRegion(string regionName, Type viewType) =>
        throw new NotSupportedException();

    public IRegionManager RegisterViewWithRegion(string regionName, string viewName) =>
        throw new NotSupportedException();

    public IRegionManager RegisterViewWithRegion(string regionName, Func<object> getContentDelegate) =>
        throw new NotSupportedException();

    public void RequestNavigate(string regionName, Uri source, Action<NavigationResult> navigationCallback)
    {
        RecordNavigate(regionName, source.OriginalString);
        navigationCallback(new NavigationResult(new NavigationContext(null!, source), true));
    }

    public void RequestNavigate(string regionName, Uri source) =>
        RecordNavigate(regionName, source.OriginalString);

    public void RequestNavigate(string regionName, string source, Action<NavigationResult> navigationCallback)
    {
        RecordNavigate(regionName, source);
        navigationCallback(new NavigationResult(new NavigationContext(null!, new Uri(source, UriKind.Relative)), true));
    }

    public void RequestNavigate(string regionName, string source) =>
        RecordNavigate(regionName, source);

    public void RequestNavigate(string regionName, Uri target, Action<NavigationResult> navigationCallback, NavigationParameters navigationParameters) =>
        RequestNavigate(regionName, target, navigationCallback);

    public void RequestNavigate(string regionName, string target, Action<NavigationResult> navigationCallback, NavigationParameters navigationParameters) =>
        RequestNavigate(regionName, target, navigationCallback);

    public void RequestNavigate(string regionName, Uri target, NavigationParameters navigationParameters) =>
        RequestNavigate(regionName, target);

    public void RequestNavigate(string regionName, string target, NavigationParameters navigationParameters) =>
        RequestNavigate(regionName, target);

    private void RecordNavigate(string regionName, string viewName) =>
        NavigateRequests.Add((regionName, viewName));
}

internal sealed class FakeRegionCollection : IRegionCollection
{
    private readonly Dictionary<string, IRegion> _regions = new(StringComparer.Ordinal);

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public IRegion this[string regionName] => _regions[regionName];

    public void Add(IRegion region) => Add(region.Name, region);

    public void Add(string regionName, IRegion region)
    {
        ArgumentNullException.ThrowIfNull(region);
        ArgumentException.ThrowIfNullOrWhiteSpace(regionName);
        region.Name = regionName;
        _regions[regionName] = region;
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, region));
    }

    public bool Remove(string regionName) => _regions.Remove(regionName);

    public bool ContainsRegionWithName(string regionName) => _regions.ContainsKey(regionName);

    public IEnumerator<IRegion> GetEnumerator() => _regions.Values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class FakeRegion : IRegion
{
    private readonly List<object> _views = [];
    private readonly List<object> _active = [];

    public FakeRegion(string name)
    {
        Name = name;
        Views = new FakeViewsCollection(_views);
        ActiveViews = new FakeViewsCollection(_active);
    }

    public string Name { get; set; }

    public FakeViewsCollection Views { get; }

    public FakeViewsCollection ActiveViews { get; }

    IViewsCollection IRegion.Views => Views;

    IViewsCollection IRegion.ActiveViews => ActiveViews;

    public object? Context { get; set; }

    public IRegionManager? RegionManager { get; set; }

    public IRegionNavigationService NavigationService { get; set; } = null!;

    public Comparison<object>? SortComparison { get; set; }

    public IRegionBehaviorCollection Behaviors { get; } = null!;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IRegionManager Add(object view) => Add(view, null!);

    public IRegionManager Add(object view, string viewName) => Add(view, viewName, createRegionManagerScope: false);

    public IRegionManager Add(object view, string viewName, bool createRegionManagerScope)
    {
        _views.Add(view);
        _active.Add(view);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Views)));
        return RegionManager!;
    }

    public void Remove(object view)
    {
        _views.Remove(view);
        _active.Remove(view);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Views)));
    }

    public void RemoveAll()
    {
        _views.Clear();
        _active.Clear();
        Views.NotifyReset();
        ActiveViews.NotifyReset();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Views)));
    }

    public void Activate(object view)
    {
        if (!_active.Contains(view))
        {
            _active.Add(view);
        }
    }

    public void Deactivate(object view) => _active.Remove(view);

    public object GetView(string viewName) => null!;

    public void RequestNavigate(Uri target, Action<NavigationResult> navigationCallback)
    {
    }

    public void RequestNavigate(Uri target, Action<NavigationResult> navigationCallback, NavigationParameters navigationParameters)
    {
    }
}

internal sealed class FakeViewsCollection : IViewsCollection
{
    private readonly List<object> _items;

    public FakeViewsCollection(List<object> items)
    {
        _items = items;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public bool Contains(object value) => _items.Contains(value);

    public void NotifyReset() =>
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));

    public IEnumerator<object> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
