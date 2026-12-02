using System.Diagnostics;
using System.Runtime.InteropServices;

// This assembly's P/Invokes load Windows DLLs from System32 only, never from the exe's folder or the PATH.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PCVitals;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // The Sensor Helper: started by Windows as a service, or as an elevated copy that installs or removes it.
        // Exact, single arguments only, and before anything else (no settings, no UI, no single-instance mutex).
        if (args.Length == 1)
        {
            switch (args[0])
            {
                case SensorHelper.ServiceArg:
                    // Running as SYSTEM: DLLs loaded by name (GPU vendor libraries the sensor library looks for)
                    // come from System32 or the helper's own admin-only folder, never from a folder on the PATH.
                    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
                    System.ServiceProcess.ServiceBase.Run(new SensorService());
                    return 0;
                case SensorHelper.InstallArg:
                    return SensorHelperInstaller.Install();
                case SensorHelper.RemoveArg:
                    return SensorHelperInstaller.Remove();
            }
        }

        // "--after <pid>": started by Restart as Administrator; wait for the old copy to quit first.
        int after = Array.IndexOf(args, "--after");
        if (after >= 0 && after + 1 < args.Length && int.TryParse(args[after + 1], out int pid))
        {
            try { using var old = Process.GetProcessById(pid); old.WaitForExit(10_000); }
            catch (Exception) { }   // already gone, or not ours to wait on: start anyway
        }

        Mutex? single;
        try
        {
            single = new Mutex(true, @"Local\PCVitals.SingleInstance", out bool created);
            if (!created) return 0;   // already running: its icon is in the notification area
        }
        catch (UnauthorizedAccessException)
        {
            return 0;   // an elevated copy owns the mutex
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ErrorLog.Write("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) ErrorLog.Write("Fatal", ex); };

        using (single)
        {
            Application.Run(new TrayApp());
            single.ReleaseMutex();
        }
        return 0;
    }

    private const uint LOAD_LIBRARY_SEARCH_DEFAULT_DIRS = 0x1000;   // the app's folder, System32, AddDllDirectory folders

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetDefaultDllDirectories(uint directoryFlags);
}
