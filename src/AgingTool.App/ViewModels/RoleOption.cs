using AgingTool.App.Navigation;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.App.ViewModels;

/// <summary>Role selector item with the Chinese label shown in the account page.</summary>
public sealed class RoleOption
{
    public RoleOption(UserRole role)
    {
        Role = role;
        DisplayName = RoleDisplay.ToChinese(role);
    }

    public UserRole Role { get; }

    public string DisplayName { get; }

    public override string ToString() => DisplayName;
}
