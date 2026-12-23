using DryIoc;
using Prism.Events;
using Prism.Ioc;

namespace AgingTool.Tests.Integration;

/// <summary>
/// Prism container surface over DryIoc 4.7.7, the same container library Prism.DryIoc 8.1.97 uses.
/// The integration project stays on net10.0, so it does not reference the WPF Prism.DryIoc assembly.
/// </summary>
public sealed class DryIocPrismContainer : IContainerExtension<IContainer>
{
    private DryIocScope? _scope;

    public DryIocPrismContainer()
        : this(new Container(CreateRules()))
    {
        RegisterInstance(typeof(IEventAggregator), new EventAggregator());
    }

    public DryIocPrismContainer(IContainer container)
    {
        Instance = container;
        Instance.RegisterInstance<IContainerExtension>(this);
        Instance.RegisterInstance<IContainerProvider>(this);
    }

    public IContainer Instance { get; }

    public IScopedProvider CurrentScope => _scope!;

    public void FinalizeExtension()
    {
    }

    public IContainerRegistry RegisterInstance(Type type, object instance)
    {
        Instance.RegisterInstance(type, instance);
        return this;
    }

    public IContainerRegistry RegisterInstance(Type type, object instance, string name)
    {
        Instance.RegisterInstance(type, instance, ifAlreadyRegistered: IfAlreadyRegistered.Replace, serviceKey: name);
        return this;
    }

    public IContainerRegistry RegisterSingleton(Type from, Type to)
    {
        Instance.Register(from, to, Reuse.Singleton);
        return this;
    }

    public IContainerRegistry RegisterSingleton(Type from, Type to, string name)
    {
        Instance.Register(from, to, Reuse.Singleton, ifAlreadyRegistered: IfAlreadyRegistered.Replace, serviceKey: name);
        return this;
    }

    public IContainerRegistry RegisterSingleton(Type type, Func<object> factoryMethod)
    {
        Instance.RegisterDelegate(type, _ => factoryMethod(), Reuse.Singleton);
        return this;
    }

    public IContainerRegistry RegisterSingleton(Type type, Func<IContainerProvider, object> factoryMethod)
    {
        Instance.RegisterDelegate(type, _ => factoryMethod(this), Reuse.Singleton);
        return this;
    }

    public IContainerRegistry RegisterManySingleton(Type type, params Type[] serviceTypes)
    {
        Instance.RegisterMany(ServiceTypesOrImplementedInterfaces(type, serviceTypes), type, Reuse.Singleton);
        return this;
    }

    public IContainerRegistry Register(Type from, Type to)
    {
        Instance.Register(from, to, Reuse.Transient);
        return this;
    }

    public IContainerRegistry Register(Type from, Type to, string name)
    {
        Instance.Register(from, to, Reuse.Transient, ifAlreadyRegistered: IfAlreadyRegistered.Replace, serviceKey: name);
        return this;
    }

    public IContainerRegistry Register(Type type, Func<object> factoryMethod)
    {
        Instance.RegisterDelegate(type, _ => factoryMethod());
        return this;
    }

    public IContainerRegistry Register(Type type, Func<IContainerProvider, object> factoryMethod)
    {
        Instance.RegisterDelegate(type, _ => factoryMethod(this));
        return this;
    }

    public IContainerRegistry RegisterMany(Type type, params Type[] serviceTypes)
    {
        Instance.RegisterMany(ServiceTypesOrImplementedInterfaces(type, serviceTypes), type, Reuse.Transient);
        return this;
    }

    public IContainerRegistry RegisterScoped(Type from, Type to)
    {
        Instance.Register(from, to, Reuse.ScopedOrSingleton);
        return this;
    }

    public IContainerRegistry RegisterScoped(Type type, Func<object> factoryMethod)
    {
        Instance.RegisterDelegate(type, _ => factoryMethod(), Reuse.ScopedOrSingleton);
        return this;
    }

    public IContainerRegistry RegisterScoped(Type type, Func<IContainerProvider, object> factoryMethod)
    {
        Instance.RegisterDelegate(type, _ => factoryMethod(this), Reuse.ScopedOrSingleton);
        return this;
    }

    public bool IsRegistered(Type type) => Instance.IsRegistered(type);

    public bool IsRegistered(Type type, string name) => Instance.IsRegistered(type, name);

    public object Resolve(Type type) => Resolve(type, Array.Empty<(Type, object)>());

    public object Resolve(Type type, string name) => Resolve(type, name, Array.Empty<(Type, object)>());

    public object Resolve(Type type, params (Type Type, object Instance)[] parameters)
    {
        try
        {
            var resolver = _scope?.Resolver ?? Instance;
            return resolver.Resolve(type, args: parameters.Select(parameter => parameter.Instance).ToArray());
        }
        catch (Exception ex)
        {
            throw new ContainerResolutionException(type, ex);
        }
    }

    public object Resolve(Type type, string name, params (Type Type, object Instance)[] parameters)
    {
        try
        {
            var resolver = _scope?.Resolver ?? Instance;
            return resolver.Resolve(type, name, args: parameters.Select(parameter => parameter.Instance).ToArray());
        }
        catch (Exception ex)
        {
            throw new ContainerResolutionException(type, name, ex);
        }
    }

    public IScopedProvider CreateScope()
    {
        _scope = new DryIocScope(Instance.OpenScope());
        return _scope;
    }

    private static Rules CreateRules() =>
        Rules.Default
            .WithConcreteTypeDynamicRegistrations(reuse: Reuse.Transient)
            .With(Made.Of(FactoryMethod.ConstructorWithResolvableArguments))
            .WithFactorySelector(Rules.SelectLastRegisteredFactory());

    private static Type[] ServiceTypesOrImplementedInterfaces(Type type, Type[] serviceTypes) =>
        serviceTypes.Length == 0 ? type.GetInterfaces() : serviceTypes;

    private sealed class DryIocScope : IScopedProvider
    {
        public DryIocScope(IResolverContext resolver)
        {
            Resolver = resolver;
        }

        public IResolverContext Resolver { get; private set; }

        public bool IsAttached { get; set; }

        public IScopedProvider CurrentScope => this;

        public IScopedProvider CreateScope() => this;

        public object Resolve(Type type) => Resolve(type, Array.Empty<(Type, object)>());

        public object Resolve(Type type, string name) => Resolve(type, name, Array.Empty<(Type, object)>());

        public object Resolve(Type type, params (Type Type, object Instance)[] parameters)
        {
            try
            {
                return Resolver.Resolve(type, args: parameters.Select(parameter => parameter.Instance).ToArray());
            }
            catch (Exception ex)
            {
                throw new ContainerResolutionException(type, ex);
            }
        }

        public object Resolve(Type type, string name, params (Type Type, object Instance)[] parameters)
        {
            try
            {
                return Resolver.Resolve(type, name, args: parameters.Select(parameter => parameter.Instance).ToArray());
            }
            catch (Exception ex)
            {
                throw new ContainerResolutionException(type, name, ex);
            }
        }

        public void Dispose()
        {
            Resolver.Dispose();
        }
    }
}
