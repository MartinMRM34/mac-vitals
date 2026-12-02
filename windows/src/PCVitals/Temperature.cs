using LibreHardwareMonitor.Hardware;

namespace PCVitals;

public enum TempSource { Auto, Cpu, Gpu, Ssd, Board, Off }

public static class TempSourceInfo
{
    public static readonly TempSource[] Sensors = { TempSource.Cpu, TempSource.Gpu, TempSource.Ssd, TempSource.Board };

    public static string Title(this TempSource source) => source switch
    {
        TempSource.Auto => "Auto",
        TempSource.Cpu => "CPU",
        TempSource.Gpu => "GPU",
        TempSource.Ssd => "SSD",
        TempSource.Board => "Board",
        _ => "Off",
    };

    /// <summary>°C at which each sensor turns the dot blue (warm) and red (hot).</summary>
    public static (double Warm, double Hot) Thresholds(this TempSource source) => source switch
    {
        TempSource.Gpu => (78, 88),
        TempSource.Ssd => (60, 70),
        TempSource.Board => (55, 70),
        _ => (80, 95),   // CPU
    };

    public static Level LevelFor(TempSource source, double celsius)
    {
        var (warm, hot) = source.Thresholds();
        return celsius >= hot ? Level.Hot : celsius >= warm ? Level.Warm : Level.Ok;
    }
}

public sealed record Fan(string Name, double Rpm);

/// <summary>One reading of every sensor PC Vitals knows about. A null value means "not readable".</summary>
public sealed record TempReading(
    double? Cpu, double? Gpu, double? Ssd, double? Board,
    string? CpuName, string? GpuName, string? SsdName, string? BoardName,
    IReadOnlyList<Fan> Fans)
{
    public double? Value(TempSource source) => source switch
    {
        TempSource.Cpu => Cpu,
        TempSource.Gpu => Gpu,
        TempSource.Ssd => Ssd,
        TempSource.Board => Board,
        _ => null,
    };

    public string? Name(TempSource source) => source switch
    {
        TempSource.Cpu => CpuName,
        TempSource.Gpu => GpuName,
        TempSource.Ssd => SsdName,
        TempSource.Board => BoardName,
        _ => null,
    };

    /// <summary>Auto picks the CPU when it can be read, then the GPU.</summary>
    public TempSource Resolve(TempSource chosen) =>
        chosen != TempSource.Auto ? chosen : Cpu is not null ? TempSource.Cpu : Gpu is not null ? TempSource.Gpu
            : Board is not null ? TempSource.Board : Ssd is not null ? TempSource.Ssd : TempSource.Cpu;
}

/// <summary>
/// Temperatures and fan speeds from LibreHardwareMonitorLib. Optional, like macmon on the Mac:
/// GPU sensors (NVIDIA, AMD, Intel) are read through the graphics driver and work as a normal user;
/// CPU, motherboard and most SSD sensors need the free PawnIO driver and PC Vitals running as administrator.
/// Opened lazily on a background thread, closed when the source is set to Off or the app quits.
/// </summary>
public sealed class TemperatureReader : IDisposable
{
    private readonly object _gate = new();
    private Computer? _computer;
    private int _tick;

    // Back-off after a failed open or read: retry after 30 s, then 2 min, then every 10 min.
    private static readonly long[] RetryDelaysMs = { 30_000, 120_000, 600_000 };
    private int _failures;
    private long _retryAt;          // Environment.TickCount64; 0 = no back-off
    private bool _failureLogged;    // only the first failure goes to the error log
    private volatile bool _unavailable;

    /// <summary>True after a failed open or read, until a later attempt succeeds.</summary>
    public bool Unavailable => _unavailable;

    public static bool IsElevated => Elevation.IsElevated;

    public static bool PawnIoInstalled
    {
        get
        {
            try { return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
            catch { return false; }
        }
    }

    /// <summary>Blocking; call from a background thread. The first call takes a second or two while sensors are found.</summary>
    public TempReading? Read()
    {
        lock (_gate)
        {
            if (_retryAt != 0 && Environment.TickCount64 < _retryAt) return null;
            try
            {
                if (_computer is null)
                {
                    _computer = new Computer
                    {
                        IsCpuEnabled = true,
                        IsGpuEnabled = true,
                        IsMotherboardEnabled = true,
                        IsStorageEnabled = true,
                    };
                    _computer.Open();
                }
                _tick++;
                foreach (var hardware in _computer.Hardware)
                {
                    // SMART reads are slower and SSD temperatures move slowly: every 5th sample (10 s) is plenty.
                    if (hardware.HardwareType == HardwareType.Storage && _tick % 5 != 1) continue;
                    Update(hardware);
                }
                var reading = Collect(_computer);
                _failures = 0;
                _retryAt = 0;
                _unavailable = false;
                return reading;
            }
            catch (Exception ex)
            {
                if (!_failureLogged)
                {
                    _failureLogged = true;
                    ErrorLog.Write("Temperature read failed (retrying after 30 s, 2 min, then every 10 min)", ex);
                }
                CloseLocked();
                _retryAt = Environment.TickCount64 + RetryDelaysMs[Math.Min(_failures, RetryDelaysMs.Length - 1)];
                _failures++;
                _unavailable = true;
                return null;
            }
        }
    }

    private static void Update(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware) Update(sub);
    }

    private static TempReading Collect(Computer computer)
    {
        double? cpu = null, gpu = null, ssd = null, board = null;
        string? cpuName = null, gpuName = null, ssdName = null, boardName = null;
        var fans = new List<Fan>();

        foreach (var hw in computer.Hardware)
        {
            var temps = AllSensors(hw).Where(x => x.Sensor.SensorType == SensorType.Temperature && Plausible(x.Sensor.Value)).ToList();
            foreach (var (owner, fan) in AllSensors(hw).Where(x => x.Sensor.SensorType == SensorType.Fan && x.Sensor.Value is > 0))
                fans.Add(new Fan(FanName(hw, owner, fan), fan.Value!.Value));

            switch (hw.HardwareType)
            {
                case HardwareType.Cpu when cpu is null:
                    var c = Pick(temps, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "Core Max", "Core Average");
                    if (c is not null) { cpu = c; cpuName = hw.Name; }
                    break;
                case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel when gpu is null:
                    var g = Pick(temps, "GPU Core", "GPU Edge", "GPU Hot Spot");
                    if (g is not null) { gpu = g; gpuName = hw.Name; }
                    break;
                case HardwareType.Storage:
                    var d = Pick(temps, "Composite Temperature", "Temperature");
                    if (d is not null && (ssd is null || d > ssd)) { ssd = d; ssdName = hw.Name; }   // the warmest drive
                    break;
                case HardwareType.Motherboard when board is null:
                    var b = Pick(temps, "System", "Motherboard", "PCH", "Chipset");
                    if (b is not null) { board = b; boardName = hw.Name; }
                    break;
            }
        }
        return new TempReading(cpu, gpu, ssd, board, cpuName, gpuName, ssdName, boardName, fans.Take(8).ToList());
    }

    private static IEnumerable<(IHardware Owner, ISensor Sensor)> AllSensors(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return (hw, s);
        foreach (var sub in hw.SubHardware)
            foreach (var pair in AllSensors(sub)) yield return pair;
    }

    /// <summary>First sensor whose name matches a preferred name, else the warmest one.</summary>
    private static double? Pick(List<(IHardware Owner, ISensor Sensor)> temps, params string[] preferred)
    {
        if (temps.Count == 0) return null;
        foreach (var name in preferred)
        {
            var match = temps.FirstOrDefault(t => t.Sensor.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                               || t.Sensor.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (match.Sensor is not null) return match.Sensor.Value;
        }
        return temps.Max(t => t.Sensor.Value);
    }

    /// <summary>Super I/O chips report unconnected inputs as 0, -128 or 127 °C.</summary>
    private static bool Plausible(float? value) => value is > 5 and < 125;

    private static string FanName(IHardware hw, IHardware owner, ISensor fan) => hw.HardwareType switch
    {
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => fan.Name.StartsWith("GPU") ? fan.Name : $"GPU {fan.Name}",
        _ => fan.Name,
    };

    /// <summary>Closes the sensors (temperatures set to Off). Turning them on again tries straight away.</summary>
    public void Close()
    {
        lock (_gate)
        {
            CloseLocked();
            _failures = 0;
            _retryAt = 0;
            _unavailable = false;
        }
    }

    private void CloseLocked()
    {
        try { _computer?.Close(); } catch { }
        _computer = null;
        _tick = 0;
    }

    public void Dispose() => Close();
}
