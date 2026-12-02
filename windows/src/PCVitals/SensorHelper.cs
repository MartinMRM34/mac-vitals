using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PCVitals;

/// <summary>
/// The optional Sensor Helper: a tiny Windows service that reads CPU, motherboard and SSD temperatures (which need
/// the PawnIO driver and administrator rights) so that PC Vitals itself can always run as a normal user.
///
/// It is this same exe, copied once into Program Files (where only administrators can change it) and started by
/// Windows with <c>--sensor-service</c>. It accepts no commands: on every connection to its pipe it writes one JSON
/// reply with the latest reading, and normal programs can only read the pipe, never write to it.
/// </summary>
public static class SensorHelper
{
    public const string ServiceName = "PCVitalsSensors";
    public const string DisplayName = "PC Vitals Sensor Helper";
    public const string PipeName = "PCVitals.Sensors";
    public const int Protocol = 1;
    public const string ServiceArg = "--sensor-service", InstallArg = "--install-helper", RemoveArg = "--remove-helper";

    /// <summary>%ProgramFiles%\PC Vitals\Sensor Helper, from the known-folder API (not an environment variable).</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PC Vitals", "Sensor Helper");

    public static string AppVersion { get; } =
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "")
        .Split('+')[0];

    /// <summary>Whether the service is registered with Windows (cached for 5 s; it's read every 2 s).</summary>
    public static bool Installed
    {
        get
        {
            long now = Environment.TickCount64;
            if (now - _installedCheckedAt > 5_000)
            {
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName);
                    _installed = key is not null;
                }
                catch { _installed = false; }
                _installedCheckedAt = now;
            }
            return _installed;
        }
    }
    private static volatile bool _installed;
    private static long _installedCheckedAt = -10_000;

    public static void ForgetInstalledState() => _installedCheckedAt = -10_000;
}

/// <summary>What the helper sends: its protocol and version, whether PawnIO is installed, and the reading (null while
/// the sensors back off after a failure).</summary>
public sealed record SensorReply(int Protocol, string AppVersion, bool PawnIo, TempReading? Reading);

/// <summary>The app's side: asks the helper for a reading. Returns null when the helper isn't there or can't be trusted.</summary>
public static class SensorHelperClient
{
    private const int MaxReply = 64 * 1024;

    /// <summary>Blocking, up to about 4.5 s (the helper's first read after a quiet minute opens the sensors);
    /// call from a background thread.</summary>
    public static SensorReply? Query()
    {
        if (!SensorHelper.Installed) return null;
        try
        {
            // Read-only: the app never sends anything, and the pipe only lets signed-in users read.
            using var pipe = new NamedPipeClientStream(".", SensorHelper.PipeName, PipeDirection.In, PipeOptions.Asynchronous);
            pipe.Connect(500);
            if (!IsGenuine(pipe)) return null;

            // The reply: its length (4 bytes, little-endian), then that much JSON.
            using var cts = new CancellationTokenSource(4_000);
            var header = new byte[4];
            pipe.ReadExactlyAsync(header, cts.Token).AsTask().GetAwaiter().GetResult();
            int length = BitConverter.ToInt32(header);
            if (length <= 0 || length > MaxReply) return null;
            var body = new byte[length];
            pipe.ReadExactlyAsync(body, cts.Token).AsTask().GetAwaiter().GetResult();
            var reply = JsonSerializer.Deserialize<SensorReply>(body);
            return reply is { Protocol: SensorHelper.Protocol } ? reply : null;
        }
        catch (Exception)
        {
            return null;   // not running, busy, timed out or garbled: the app falls back to reading sensors itself
        }
    }

    /// <summary>
    /// Whether the pipe belongs to the helper and not to a normal program that took the name while the helper was
    /// restarting. The pipe's owner is set by Windows from its creator: only SYSTEM or an administrator can be
    /// SYSTEM or Administrators, and only a service runs in session 0.
    /// </summary>
    private static bool IsGenuine(NamedPipeClientStream pipe)
    {
        if (!Pipes.GetNamedPipeServerSessionId(pipe.SafePipeHandle, out uint session) || session != 0) return false;
        var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner is not null && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid)
                                     || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
    }

    private static class Pipes
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint sessionId);
    }
}

/// <summary>The helper itself, run by Windows as a LocalSystem service.</summary>
public sealed class SensorService : ServiceBase
{
    private const long FreshMs = 1_500;      // one sensor read serves every request within 1.5 s
    private const int IdleCloseMs = 60_000;  // no app asking for a minute: close the sensors (and PawnIO)

    private readonly TemperatureReader _reader = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private TempReading? _last;
    private long _lastAt = long.MinValue / 2;

    public SensorService()
    {
        ServiceName = SensorHelper.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanPauseAndContinue = false;
        AutoLog = false;
    }

    protected override void OnStart(string[] args) => _loop = Task.Run(() => ServeAsync(_stop.Token));

    protected override void OnStop()
    {
        _stop.Cancel();
        try { _loop?.Wait(5_000); } catch { }
        _reader.Dispose();
    }

    protected override void OnShutdown() => OnStop();

    private async Task ServeAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                // One instance at a time, and every one is created as the first: if anyone else took the name between
                // two connections, this fails (and retries in a second) instead of joining their pipe.
                using var pipe = NamedPipeServerStreamAcl.Create(SensorHelper.PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,
                    0, 0, PipeAcl());

                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    idle.CancelAfter(IdleCloseMs);
                    try { await pipe.WaitForConnectionAsync(idle.Token); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    {
                        _reader.Close();   // nobody asked for a minute
                        _last = null;
                        _lastAt = long.MinValue / 2;
                        continue;
                    }
                }

                byte[] json = JsonSerializer.SerializeToUtf8Bytes(Reply());
                var reply = new byte[4 + json.Length];
                BitConverter.TryWriteBytes(reply, json.Length);
                json.CopyTo(reply, 4);
                using var io = CancellationTokenSource.CreateLinkedTokenSource(stop);
                io.CancelAfter(2_000);
                await pipe.WriteAsync(reply, io.Token);
                await pipe.FlushAsync(io.Token);
                // The app hangs up as soon as it has the whole reply (it knows the length). Wait for that, so the reply
                // isn't thrown away by closing too early. Users can't write to the pipe, so this only sees the hang-up.
                var discard = new byte[256];
                while (await pipe.ReadAsync(discard, io.Token) > 0) { }
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                // a client that didn't read or hang up within 2 s: drop it and serve the next one
            }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                try { await Task.Delay(1_000, stop); } catch (OperationCanceledException) { }
            }
        }
    }

    private SensorReply Reply()
    {
        long now = Environment.TickCount64;
        if (now - _lastAt >= FreshMs)
        {
            _last = _reader.Read();
            _lastAt = now;
        }
        return new SensorReply(SensorHelper.Protocol, SensorHelper.AppVersion, TemperatureReader.PawnIoInstalled, _last);
    }

    /// <summary>SYSTEM and Administrators: full control. Signed-in users: read only (the reply, and the pipe's owner
    /// so the app can check it). They can't write to it or create another instance of it to pose as the helper.</summary>
    private static PipeSecurity PipeAcl()
    {
        var acl = new PipeSecurity();
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return acl;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reader.Dispose();
            _stop.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// Installs, updates and removes the helper. <see cref="RunElevated"/> runs in the app and starts an elevated copy of
/// this exe (one UAC prompt); <see cref="Install"/> and <see cref="Remove"/> run in that elevated copy.
/// </summary>
public static class SensorHelperInstaller
{
    public const int Ok = 0, Cancelled = 1223, NotElevated = 740, Failed = 1;

    /// <summary>Runs this exe as administrator with <paramref name="arg"/> and waits. Returns its exit code,
    /// or <see cref="Cancelled"/> if the user said no to the UAC prompt.</summary>
    public static int RunElevated(string arg)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown exe path");
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, arg) { UseShellExecute = true, Verb = "runas" });
            if (p is null) return Failed;
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Cancelled)
        {
            return Cancelled;
        }
        finally
        {
            SensorHelper.ForgetInstalledState();
        }
    }

    /// <summary>In the elevated copy: copies this build into Program Files and (re)registers and starts the service.</summary>
    public static int Install()
    {
        if (!Elevation.IsElevated) return NotElevated;
        try
        {
            string target = SensorHelper.Folder;
            string source = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
            StopService();
            if (!source.Equals(target, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(target);
                CopyBuild(source, target);
            }
            string exe = Path.Combine(target, "PCVitals.exe");
            string binPath = $"\"{exe}\" {SensorHelper.ServiceArg}";
            if (ServiceExists())
                Sc("config", SensorHelper.ServiceName, "binPath=", binPath, "start=", "auto", "obj=", "LocalSystem");
            else
                Sc("create", SensorHelper.ServiceName, "binPath=", binPath, "start=", "auto", "obj=", "LocalSystem",
                    "DisplayName=", SensorHelper.DisplayName);
            // Nice to have: a failure here mustn't leave the service registered but never started.
            TrySc("description", SensorHelper.ServiceName,
                "Reads CPU, motherboard and SSD temperatures for PC Vitals, so PC Vitals can run as a normal user. Accepts no commands.");
            TrySc("failure", SensorHelper.ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/60000/restart/60000");
            using (var sc = new ServiceController(SensorHelper.ServiceName))
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }
            return Ok;
        }
        catch (Exception)
        {
            return Failed;
        }
    }

    /// <summary>In the elevated copy: stops and deletes the service and its folder.</summary>
    public static int Remove()
    {
        if (!Elevation.IsElevated) return NotElevated;
        try
        {
            StopService();
            if (ServiceExists()) Sc("delete", SensorHelper.ServiceName);
            string folder = SensorHelper.Folder;
            for (int i = 0; i < 10 && Directory.Exists(folder); i++)
            {
                try { Directory.Delete(folder, recursive: true); }
                catch (IOException) { Thread.Sleep(500); }   // the service's process may take a moment to exit
                catch (UnauthorizedAccessException) { Thread.Sleep(500); }
            }
            string parent = Path.GetDirectoryName(folder)!;
            if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            return Directory.Exists(folder) ? Failed : Ok;
        }
        catch (Exception)
        {
            return Failed;
        }
    }

    private static bool ServiceExists() => ServiceController.GetServices().Any(s =>
    {
        using (s) return s.ServiceName.Equals(SensorHelper.ServiceName, StringComparison.OrdinalIgnoreCase);
    });

    private static void StopService()
    {
        if (!ServiceExists()) return;
        using var sc = new ServiceController(SensorHelper.ServiceName);
        if (sc.Status is not ServiceControllerStatus.Stopped and not ServiceControllerStatus.StopPending) sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
        Thread.Sleep(500);   // let the process exit and release its files
    }

    /// <summary>
    /// Empties the helper's folder, then copies this build into it. A release is one exe, and only the exe is copied,
    /// whatever else sits next to it (a Downloads folder). A development build (dotnet build) is an exe plus DLLs,
    /// .json files and a runtimes folder from its own bin folder, so those come too.
    /// </summary>
    private static void CopyBuild(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(target)) DeleteWithRetry(file);
        foreach (var dir in Directory.EnumerateDirectories(target)) Directory.Delete(dir, recursive: true);

        string exe = Environment.ProcessPath!;
        CopyWithRetry(exe, Path.Combine(target, "PCVitals.exe"));
        // Single-file: the app's own assembly has no file of its own. Decided by how this exe was built, not by
        // which files happen to be next to it.
#pragma warning disable IL3000   // the empty Location in a single-file app is exactly what this checks
        if (string.IsNullOrEmpty(typeof(SensorHelperInstaller).Assembly.Location)) return;
#pragma warning restore IL3000
        foreach (var file in Directory.EnumerateFiles(source))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is ".dll" or ".json") CopyWithRetry(file, Path.Combine(target, Path.GetFileName(file)));
        }
        string runtimes = Path.Combine(source, "runtimes");
        if (Directory.Exists(runtimes))
            foreach (var file in Directory.EnumerateFiles(runtimes, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                CopyWithRetry(file, to);
            }
    }

    private static void CopyWithRetry(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try { File.Copy(from, to, overwrite: true); return; }
            catch (IOException) when (i < 10) { Thread.Sleep(500); }
        }
    }

    private static void DeleteWithRetry(string path)
    {
        for (int i = 0; ; i++)
        {
            try { File.Delete(path); return; }
            catch (IOException) when (i < 10) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (i < 10) { Thread.Sleep(500); }
        }
    }

    private static void TrySc(params string[] args)
    {
        try { Sc(args); } catch (Exception) { }
    }

    private static void Sc(params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"sc {args[0]} failed with {p.ExitCode}");
    }
}
