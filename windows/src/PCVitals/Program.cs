using System.Diagnostics;
using System.Runtime.InteropServices;

// This assembly's P/Invokes load Windows DLLs from System32 only, never from the exe's folder or the PATH.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PCVitals;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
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
            if (!created) return;   // already running: its icon is in the notification area
        }
        catch (UnauthorizedAccessException)
        {
            return;   // an elevated copy owns the mutex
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
    }
}
