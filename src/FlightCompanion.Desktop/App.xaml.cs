using System.Windows;
using System.Windows.Threading;
using FlightCompanion.Logging;

namespace FlightCompanion.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DebugLog.Instance.Start(AppPaths.LogDir);
        DispatcherUnhandledException += (_, ex) => DebugLog.Instance.Write("error", "UI exception: " + ex.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => DebugLog.Instance.Write("error", "Unhandled exception: " + ex.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, ex) => DebugLog.Instance.Write("error", "Task exception: " + ex.Exception);
        DebugLog.Instance.Write("app", $"starting; {Environment.OSVersion}; .NET {Environment.Version}; data folder {AppPaths.DataDir}");
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DebugLog.Instance.Write("app", "exiting");
        DebugLog.Instance.Dispose();
        base.OnExit(e);
    }
}
