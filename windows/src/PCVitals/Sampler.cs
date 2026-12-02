using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PCVitals;

public enum Level { Ok = 0, Warm = 1, Hot = 2 }

/// <summary>One row in the top-apps list. Processes with the same name (Chrome, svchost) are merged.</summary>
public sealed record ProcessRow(string Name, double Cpu, ulong Memory, int Count);

/// <summary>Everything the app shows, read in one pass.</summary>
public sealed class Snapshot
{
    public double CpuUser;
    public double CpuSystem;
    public ulong MemTotal;
    public ulong MemAvailable;
    public ulong MemModified;
    public ulong MemStandby;      // "Cached" in Task Manager
    public ulong MemFree;
    public uint MemLoad;          // Windows' own memory load, 0–100
    public ulong CommitUsed;
    public ulong CommitLimit;
    public int ProcessCount;
    public TimeSpan Uptime;
    public List<ProcessRow> Processes = new();

    public double CpuTotal => Math.Min(100, CpuUser + CpuSystem);
    /// <summary>"In use" as Task Manager counts it: everything that isn't free, standby or modified.</summary>
    public ulong MemInUse => MemTotal > MemAvailable + MemModified ? MemTotal - MemAvailable - MemModified : 0;
    public double MemUsedFraction => MemTotal == 0 ? 0 : Math.Min(1, (double)MemInUse / MemTotal);

    public Level MemoryLevel => MemLoad >= 95 ? Level.Hot : MemLoad >= 85 ? Level.Warm : Level.Ok;
    public string MemoryLabel => MemoryLevel switch { Level.Hot => "Critical", Level.Warm => "High", _ => "Normal" };
}

/// <summary>
/// Reads CPU, memory and processes straight from Windows. No shell commands, no admin rights:
/// GetSystemTimes for CPU, GlobalMemoryStatusEx + GetPerformanceInfo for memory, and one
/// NtQuerySystemInformation call for every process (the same source Task Manager uses).
/// </summary>
public sealed class Sampler : IDisposable
{
    private readonly object _gate = new();
    private bool _disposed;
    private ulong _lastIdle, _lastKernel, _lastUser;
    private readonly Dictionary<long, (long Created, long CpuTime)> _lastProc = new();
    private long _lastProcStamp;
    private IntPtr _buffer = IntPtr.Zero;
    private int _bufferSize = 1 << 20;
    private MemoryCounters? _counters;
    private bool _countersTried;

    public Snapshot Sample(bool includeProcesses)
    {
        lock (_gate)
        {
            return _disposed ? new Snapshot() : SampleLocked(includeProcesses);   // disposed: shutting down
        }
    }

    /// <summary>Frees the process buffer and the memory performance counters. Waits for a sample in progress.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _counters?.Dispose();
            _counters = null;
            if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }
    }

    private Snapshot SampleLocked(bool includeProcesses)
    {
        var s = new Snapshot();
        ReadCpu(s);
        ReadMemory(s);
        s.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (includeProcesses) ReadProcesses(s);
        else _lastProc.Clear();   // a stale baseline would show a spike when the panel next opens
        return s;
    }

    private void ReadCpu(Snapshot s)
    {
        if (!Native.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt)) return;
        ulong idle = idleFt.Value, kernel = kernelFt.Value, user = userFt.Value;
        if (_lastKernel != 0)
        {
            double dIdle = idle - _lastIdle, dKernel = kernel - _lastKernel, dUser = user - _lastUser;
            double total = dKernel + dUser;   // kernel time includes idle time
            if (total > 0)
            {
                s.CpuUser = Math.Clamp(dUser / total * 100, 0, 100);
                s.CpuSystem = Math.Clamp((dKernel - dIdle) / total * 100, 0, 100);
            }
        }
        _lastIdle = idle; _lastKernel = kernel; _lastUser = user;
    }

    private void ReadMemory(Snapshot s)
    {
        var status = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (Native.GlobalMemoryStatusEx(ref status))
        {
            s.MemTotal = status.ullTotalPhys;
            s.MemAvailable = status.ullAvailPhys;
            s.MemLoad = status.dwMemoryLoad;
        }
        if (Native.GetPerformanceInfo(out var perf, (uint)Marshal.SizeOf<Native.PERFORMANCE_INFORMATION>()))
        {
            ulong page = perf.PageSize;
            s.CommitUsed = perf.CommitTotal * page;
            s.CommitLimit = perf.CommitLimit * page;
            s.ProcessCount = (int)perf.ProcessCount;
            // Fallback split of "available" if the performance counters below are unavailable.
            s.MemStandby = Math.Min(perf.SystemCache * page, s.MemAvailable);
            s.MemFree = s.MemAvailable - s.MemStandby;
        }

        if (!_countersTried)
        {
            _countersTried = true;
            _counters = MemoryCounters.TryCreate();
        }
        if (_counters?.Read() is { } exact)
        {
            s.MemModified = exact.Modified;
            s.MemStandby = exact.Standby;
            s.MemFree = exact.Free;
        }
    }

    private void ReadProcesses(Snapshot s)
    {
        if (IntPtr.Size != 8) return;   // the offsets below are for 64-bit Windows (x64 and Arm64)
        int status;
        while (true)
        {
            if (_buffer == IntPtr.Zero) _buffer = Marshal.AllocHGlobal(_bufferSize);
            status = Native.NtQuerySystemInformation(Native.SystemProcessInformation, _buffer, _bufferSize, out var needed);
            if (status != Native.STATUS_INFO_LENGTH_MISMATCH) break;
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            _bufferSize = Math.Max(_bufferSize * 2, needed + (64 << 10));
            if (_bufferSize > 64 << 20) return;
        }
        if (status != 0) return;

        long now = Stopwatch.GetTimestamp();
        double elapsed100ns = _lastProcStamp == 0 ? 0 : (now - _lastProcStamp) * (10_000_000.0 / Stopwatch.Frequency);
        int cores = Math.Max(1, Environment.ProcessorCount);
        var seen = new Dictionary<long, (long, long)>();
        var groups = new Dictionary<string, (double Cpu, ulong Mem, int Count)>(StringComparer.OrdinalIgnoreCase);

        int offset = 0;
        while (true)
        {
            IntPtr entry = _buffer + offset;
            int next = Marshal.ReadInt32(entry, 0);
            long privateWorkingSet = Marshal.ReadInt64(entry, 8);
            long created = Marshal.ReadInt64(entry, 32);
            long userTime = Marshal.ReadInt64(entry, 40);
            long kernelTime = Marshal.ReadInt64(entry, 48);
            ushort nameBytes = (ushort)Marshal.ReadInt16(entry, 56);
            IntPtr namePtr = Marshal.ReadIntPtr(entry, 64);
            long pid = Marshal.ReadInt64(entry, 80);

            if (pid != 0)   // skip "System Idle Process"
            {
                string name = nameBytes > 0 && namePtr != IntPtr.Zero ? Marshal.PtrToStringUni(namePtr, nameBytes / 2) : "System";
                name = FriendlyName(name);
                long cpuTime = userTime + kernelTime;
                double cpu = 0;
                if (elapsed100ns > 0 && _lastProc.TryGetValue(pid, out var last) && last.Created == created)
                    cpu = Math.Max(0, (cpuTime - last.CpuTime) / (elapsed100ns * cores) * 100);
                seen[pid] = (created, cpuTime);

                groups.TryGetValue(name, out var g);
                groups[name] = (g.Cpu + cpu, g.Mem + (ulong)Math.Max(0, privateWorkingSet), g.Count + 1);
            }
            if (next == 0) break;
            offset += next;
        }

        _lastProc.Clear();
        foreach (var (pid, value) in seen) _lastProc[pid] = value;
        _lastProcStamp = now;
        s.Processes = groups.Select(g => new ProcessRow(g.Key, Math.Min(100, g.Value.Cpu), g.Value.Mem, g.Value.Count)).ToList();
    }

    private static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["vmmem"] = "Virtual machines (WSL, Docker)",
        ["vmmemWSL"] = "WSL",
        ["MsMpEng"] = "Microsoft Defender",
        ["dwm"] = "Desktop Window Manager",
        ["svchost"] = "Service Host (svchost)",
        ["msedgewebview2"] = "Edge WebView2",
        ["Memory Compression"] = "Memory Compression",
    };

    private static string FriendlyName(string image)
    {
        string name = image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? image[..^4] : image;
        return Friendly.TryGetValue(name, out var friendly) ? friendly : name;
    }

    /// <summary>"Intel Core i7-13700K · 32 GB · Windows 11 Pro 24H2"</summary>
    public static string MachineDescription()
    {
        var parts = new List<string>();
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (cpu?.GetValue("ProcessorNameString") is string cpuName)
                parts.Add(string.Join(' ', cpuName.Replace("(R)", "").Replace("(TM)", "").Replace(" CPU", "")
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !w.StartsWith("@") && !w.EndsWith("GHz"))));
        }
        catch { }

        var status = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (Native.GlobalMemoryStatusEx(ref status))
            parts.Add($"{Math.Round(status.ullTotalPhys / 1073741824.0)} GB");

        try
        {
            using var nt = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string product = nt?.GetValue("ProductName") as string ?? "Windows";
            // ProductName still says "Windows 10" on Windows 11; the build number tells them apart.
            if (Environment.OSVersion.Version.Build >= 22000) product = product.Replace("Windows 10", "Windows 11");
            string display = nt?.GetValue("DisplayVersion") as string ?? "";
            parts.Add($"{product} {display}".Trim());
        }
        catch { }
        return string.Join(" · ", parts);
    }
}

/// <summary>Task Manager's memory split (in use, modified, standby, free), from the Memory performance counters.</summary>
internal sealed class MemoryCounters : IDisposable
{
    private readonly PerformanceCounter[] _standby;
    private readonly PerformanceCounter _modified;
    private readonly PerformanceCounter _free;

    private MemoryCounters(PerformanceCounter[] standby, PerformanceCounter modified, PerformanceCounter free)
    {
        _standby = standby; _modified = modified; _free = free;
    }

    public static MemoryCounters? TryCreate()
    {
        var created = new List<PerformanceCounter>();
        PerformanceCounter Make(string name)
        {
            var counter = new PerformanceCounter("Memory", name, readOnly: true);
            created.Add(counter);
            return counter;
        }
        try
        {
            var standby = new[]
            {
                Make("Standby Cache Core Bytes"),
                Make("Standby Cache Normal Priority Bytes"),
                Make("Standby Cache Reserve Bytes"),
            };
            var counters = new MemoryCounters(standby, Make("Modified Page List Bytes"), Make("Free & Zero Page List Bytes"));
            if (counters.Read() is not null) return counters;
        }
        catch
        {
            // counters disabled or renamed (some non-English Windows installs): use the fallback split
        }
        foreach (var counter in created) counter.Dispose();
        return null;
    }

    public void Dispose()
    {
        foreach (var c in _standby) c.Dispose();
        _modified.Dispose();
        _free.Dispose();
    }

    public (ulong Standby, ulong Modified, ulong Free)? Read()
    {
        try
        {
            ulong standby = 0;
            foreach (var c in _standby) standby += (ulong)Math.Max(0, c.NextSample().RawValue);
            return (standby, (ulong)Math.Max(0, _modified.NextSample().RawValue), (ulong)Math.Max(0, _free.NextSample().RawValue));
        }
        catch
        {
            return null;
        }
    }
}

public static class Format
{
    public static string Bytes(ulong value)
    {
        double gb = value / 1073741824.0;
        if (gb >= 10) return $"{gb:0.0} GB";
        if (gb >= 1) return $"{gb:0.00} GB";
        return $"{value / 1048576.0:0} MB";
    }

    public static string Gigabytes(ulong value) => $"{value / 1073741824.0:0.0}";

    public static string Uptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m";
}
