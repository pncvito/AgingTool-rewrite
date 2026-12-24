namespace AgingTool.App.Navigation;

/// <summary>Loads the board-connection sidebar and the live alarm sidebar into their regions.</summary>
public static class ShellRegionLoader
{
    public static void LoadSidebars(IRegionNavigator regions)
    {
        ArgumentNullException.ThrowIfNull(regions);
        regions.RequestNavigate(RegionNames.BoardPanelRegion, ViewNames.BoardPanel);
        regions.RequestNavigate(RegionNames.AlarmPanelRegion, ViewNames.AlarmPanel);
    }
}
