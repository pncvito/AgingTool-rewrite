using System.Windows;
using AgingTool.Shared.Infrastructure;

namespace AgingTool.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // ARCH 2.6: configure Serilog before the rest of startup.
        AppLog.Configure(AppContext.BaseDirectory);
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            base.OnExit(e);
        }
        finally
        {
            AppLog.Close();
        }
    }
}
