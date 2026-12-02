using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace PCVitals;

/// <summary>
/// Open at Login and Restart as Administrator.
/// Open at Login is always the per-user Run entry, so PC Vitals starts as a normal user at sign-in. It never
/// starts elevated on its own: an elevated process started without a UAC prompt would pick up per-user
/// environment variables (COR_PROFILER, DOTNET_ROOT and the like) that any program can set. Restart as
/// Administrator stays, because the user sees and approves the UAC prompt each time.
/// PC Vitals 0.1.0 could create an elevated logon task; <see cref="CheckLegacyTaskAsync"/> and
/// <see cref="RemoveLegacyTaskAsync"/> find and remove it.
/// </summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string Name = "PC Vitals";

    public static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    private static string Schtasks => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    public static bool RunEntryExists
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) is string value && value.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    private static volatile bool _legacyTaskExists;

    /// <summary>The elevated "PC Vitals" logon task from 0.1.0, as last checked. Never queried on the UI thread.</summary>
    public static bool LegacyTaskExists => _legacyTaskExists;

    /// <summary>On while the Run entry, or a legacy task that still starts PC Vitals, is in place.</summary>
    public static bool IsEnabled => RunEntryExists || LegacyTaskExists;

    public static void Enable() => SetRunEntry(true);

    public static void Disable() => SetRunEntry(false);

    private static void SetRunEntry(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(Name, $"\"{ExePath}\"");
        else if (key.GetValue(Name) is not null) key.DeleteValue(Name, false);
    }

    /// <summary>Looks for the legacy task once, off the UI thread.</summary>
    public static async Task<bool> CheckLegacyTaskAsync()
    {
        var (code, _) = await RunSchtasksAsync($"/Query /TN \"{Name}\"").ConfigureAwait(false);
        _legacyTaskExists = code == 0;
        return _legacyTaskExists;
    }

    /// <summary>
    /// Deletes the legacy task. It was created elevated, so a normal user gets one UAC prompt.
    /// Returns true when the task is gone afterwards.
    /// </summary>
    public static async Task<bool> RemoveLegacyTaskAsync()
    {
        string args = $"/Delete /TN \"{Name}\" /F";
        if (TemperatureReader.IsElevated)
        {
            await RunSchtasksAsync(args).ConfigureAwait(false);
        }
        else
        {
            await Task.Run(async () =>
            {
                try
                {
                    using var p = Process.Start(new ProcessStartInfo(Schtasks, args)
                    {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                    });
                    if (p is not null)
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { }
                    }
                }
                catch (Win32Exception) { }   // UAC cancelled
            }).ConfigureAwait(false);
        }
        return !await CheckLegacyTaskAsync().ConfigureAwait(false);
    }

    /// <summary>Runs schtasks.exe from System32 with its output read asynchronously and a hard timeout.</summary>
    private static async Task<(int ExitCode, string Output)> RunSchtasksAsync(string arguments, int timeoutMs = 15000)
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo(Schtasks, arguments)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                },
            };
            if (!p.Start()) return (-1, "");
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                try
                {
                    await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    try { p.Kill(); } catch { }
                    return (-1, "schtasks.exe timed out");
                }
            }
            string output = await stdout.ConfigureAwait(false) + await stderr.ConfigureAwait(false);
            return (p.ExitCode, output);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    /// <summary>Starts an elevated copy (UAC prompt). Returns false if the user said no.</summary>
    public static bool RestartAsAdministrator()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ExePath, $"--after {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception)
        {
            return false;   // UAC cancelled
        }
    }
}
