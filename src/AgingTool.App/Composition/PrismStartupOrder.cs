namespace AgingTool.App.Composition;

/// <summary>
/// Prism 8.1.97 <c>PrismApplicationBase.Initialize</c> order.
/// Modules register services in <see cref="InitializeModules"/>, which runs after <see cref="CreateShell"/>.
/// </summary>
public static class PrismStartupOrder
{
    public const string RegisterTypes = "RegisterTypes";

    public const string ConfigureModuleCatalog = "ConfigureModuleCatalog";

    public const string CreateShell = "CreateShell";

    public const string InitializeModules = "InitializeModules";

    public static IReadOnlyList<string> InitializeSteps { get; } =
    [
        RegisterTypes,
        ConfigureModuleCatalog,
        CreateShell,
        InitializeModules,
    ];
}
