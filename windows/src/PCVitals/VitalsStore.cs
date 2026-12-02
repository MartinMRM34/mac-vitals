namespace PCVitals;

public sealed record HistoryPoint(double Cpu, double Memory, double? Temperature);

/// <summary>Samples every 2 seconds off the UI thread and raises <see cref="Updated"/> on the UI thread.</summary>
public sealed class VitalsStore : IDisposable
{
    public const int HistoryLength = 90;   // 3 minutes at 2 s

    public Snapshot Snapshot { get; private set; } = new();
    public IReadOnlyList<HistoryPoint> History => _history;
    public TempReading? Temps { get; private set; }
    public Settings Settings { get; }
    public string Machine { get; private set; } = "";

    /// <summary>Processes are only read while the details panel is open.</summary>
    public bool WantsProcesses
    {
        get => _wantsProcesses;
        set { bool was = _wantsProcesses; _wantsProcesses = value; if (value && !was) Refresh(); }
    }

    public event Action? Updated;

    private readonly List<HistoryPoint> _history = new();
    private readonly Sampler _sampler = new();
    private readonly TemperatureReader _temperature = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private readonly SynchronizationContext _ui;
    private bool _wantsProcesses;
    private int _sampling, _readingTemps;
    private volatile bool _disposed;

    public VitalsStore(Settings settings)
    {
        Settings = settings;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start()
    {
        Volatile.Write(ref _sampling, 1);   // keep Refresh off the sampler until it is primed
        Task.Run(() =>
        {
            try
            {
                string machine = Sampler.MachineDescription();
                _sampler.Sample(false);   // prime the CPU counters so the first visible reading is a real delta
                Post(() => Machine = machine);
            }
            catch (Exception ex) { ErrorLog.Write("Start", ex); }
            finally { Volatile.Write(ref _sampling, 0); }
        });
        _timer.Start();
        Task.Delay(600).ContinueWith(_ => Post(Refresh));
    }

    /// <summary>The source shown in the taskbar and the floating gauge (Auto resolved).</summary>
    public TempSource ActiveSource => Settings.TempSource == TempSource.Off ? TempSource.Off
        : Temps?.Resolve(Settings.TempSource) ?? (Settings.TempSource == TempSource.Auto ? TempSource.Cpu : Settings.TempSource);

    public double? Temperature => ActiveSource == TempSource.Off ? null : Temps?.Value(ActiveSource);

    public string? TemperatureLabel => Temperature is { } t ? $"{t:0} °C" : null;

    /// <summary>The sensors failed to open or read; the reader is backing off before trying again.</summary>
    public bool SensorsUnavailable => _temperature.Unavailable;

    /// <summary>The centre dot: the worse of temperature and memory load.</summary>
    public Level Level
    {
        get
        {
            var level = Snapshot.MemoryLevel;
            if (Temperature is { } t)
            {
                var tl = TempSourceInfo.LevelFor(ActiveSource, t);
                if (tl > level) level = tl;
            }
            return level;
        }
    }

    public void SetTempSource(TempSource source)
    {
        Settings.TempSource = source;
        Settings.Save();
        if (source == TempSource.Off)
        {
            Temps = null;
            Task.Run(_temperature.Close);
        }
        Updated?.Invoke();
        Refresh();
    }

    public void Refresh()
    {
        bool includeProcesses = _wantsProcesses;
        if (Interlocked.Exchange(ref _sampling, 1) == 0)
        {
            Task.Run(() =>
            {
                try
                {
                    var s = _sampler.Sample(includeProcesses);
                    Post(() => Apply(s));
                }
                catch (Exception ex) { ErrorLog.Write("Sample failed", ex); }
                finally { Volatile.Write(ref _sampling, 0); }
            });
        }

        if (Settings.TempSource != TempSource.Off && Interlocked.Exchange(ref _readingTemps, 1) == 0)
        {
            Task.Run(() =>
            {
                try
                {
                    var reading = _temperature.Read();
                    Post(() => { if (Settings.TempSource != TempSource.Off) Temps = reading; });
                }
                catch (Exception ex) { ErrorLog.Write("Temperature update failed", ex); }
                finally { Volatile.Write(ref _readingTemps, 0); }
            });
        }
    }

    /// <summary>Runs on the UI thread, unless the app is shutting down (then the post is dropped).</summary>
    private void Post(Action action)
    {
        if (_disposed) return;
        try { _ui.Post(_ => { if (!_disposed) action(); }, null); }
        catch (Exception) { }   // the UI thread's context is already gone during shutdown
    }

    private void Apply(Snapshot s)
    {
        if (s.Processes.Count == 0 && _wantsProcesses) s.Processes = Snapshot.Processes;
        Snapshot = s;
        _history.Add(new HistoryPoint(s.CpuTotal, s.MemUsedFraction * 100, Temperature));
        if (_history.Count > HistoryLength) _history.RemoveRange(0, _history.Count - HistoryLength);
        Updated?.Invoke();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _temperature.Dispose();
        _sampler.Dispose();
    }
}
