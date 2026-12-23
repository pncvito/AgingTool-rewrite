namespace AgingTool.App.Navigation;

/// <summary>Loads the board and alarm sidebar skeletons into their regions.</summary>
public static class ShellRegionLoader
{
    public static void LoadSidebars(IRegionNavigator regions)
    {
        ArgumentNullException.ThrowIfNull(regions);
        regions.RequestNavigate(RegionNames.BoardPanelRegion, ViewNames.BoardPanel);
        regions.RequestNavigate(RegionNames.AlarmPanelRegion, ViewNames.AlarmPanel);
    }
}
