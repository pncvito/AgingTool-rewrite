using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.Navigation;

/// <summary>One left-nav entry. Unauthorized items stay visible and are disabled (FR-38).</summary>
public sealed record NavItemDefinition(
    string Title,
    string ViewName,
    Permission RequiredPermission,
    bool IsFooter);
