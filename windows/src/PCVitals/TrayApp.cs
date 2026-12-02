using System.Diagnostics;
using System.Reflection;

namespace PCVitals;

/// <summary>
/// The notification-area side of PC Vitals: the gauge icon, the optional number icons, the right-click menu,
/// and ownership of the details panel and floating gauge.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    public const string RepoUrl = "https://github.com/MartinMRM34/vitals";
    private const string PawnIoCommand = "winget install namazso.PawnIO";

    private readonly Settings _settings = Settings.Load();
    private readonly VitalsStore _store;
    private readonly NotifyIcon _gauge;
    private readonly NotifyIcon _cpuNumber, _memoryNumber, _tempNumber;
    private readonly ContextMenuStrip _menu = new();
    private readonly DetailsPanel _panel;
    private readonly FloatingGauge _floating;
    private bool _lightTaskbar = SystemTheme.TaskbarUsesLight;

    public TrayApp()
    {
        _store = new VitalsStore(_settings);
        _panel = new DetailsPanel(_store, ShowTemperatureHelp);
        _floating = new FloatingGauge(_store);

        _menu.Renderer = new MenuRenderer();
        _menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };

        _gauge = MakeIcon("PC Vitals");
        _cpuNumber = MakeIcon("CPU");
        _memoryNumber = MakeIcon("Memory");
        _tempNumber = MakeIcon("Temperature");
        _gauge.Visible = true;

        _store.Updated += Update;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnThemeChanged;
        _store.Start();
        Update();
        if (_settings.ShowGauge) _floating.ShowGauge();

        // Once per run, off the UI thread: is the elevated logon task from PC Vitals 0.1.0 still there?
        // Open at Login offers to remove it when turned off.
        _ = Task.Run(Startup.CheckLegacyTaskAsync);
    }

    private NotifyIcon MakeIcon(string text)
    {
        var icon = new NotifyIcon { Text = text, ContextMenuStrip = _menu, Icon = TrayIcons.Gauge(0, 0, Level.Ok, _lightTaskbar) };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _panel.Toggle(Cursor.Position); };
        return icon;
    }

    private void OnThemeChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.General) return;
        _lightTaskbar = SystemTheme.TaskbarUsesLight;
        Update();
    }

    // ---------- live icons ----------

    private void Update()
    {
        var s = _store.Snapshot;
        SetIcon(_gauge, TrayIcons.Gauge(s.CpuTotal / 100, s.MemUsedFraction, _store.Level, _lightTaskbar));
        _gauge.Text = Truncate($"PC Vitals\nCPU {s.CpuTotal:0}%  ·  RAM {Format.Gigabytes(s.MemInUse)} of {Format.Gigabytes(s.MemTotal)} GB"
            + (_store.TemperatureLabel is { } t ? $"  ·  {_store.ActiveSource.Title()} {t}" : ""));

        UpdateNumber(_cpuNumber, _settings.NumberCpu, $"{Math.Min(99, Math.Round(s.CpuTotal)):0}", Palette.Cpu, $"CPU {s.CpuTotal:0}%");
        double gb = s.MemInUse / 1073741824.0;
        UpdateNumber(_memoryNumber, _settings.NumberMemory, gb < 9.95 ? $"{gb:0.0}" : $"{gb:0}", Palette.Memory,
            $"Memory {Format.Bytes(s.MemInUse)} of {Format.Bytes(s.MemTotal)} in use");
        var temp = _store.Temperature;
        UpdateNumber(_tempNumber, _settings.NumberTemperature && _settings.TempSource != TempSource.Off,
            temp is { } c ? $"{c:0}" : "–",
            temp is { } v ? Palette.For(TempSourceInfo.LevelFor(_store.ActiveSource, v)) : Palette.Standby,
            temp is { } d ? $"{_store.ActiveSource.Title()} {d:0} °C" : "Temperature not readable yet. Right-click for options.");
    }

    private void UpdateNumber(NotifyIcon icon, bool on, string text, Color accent, string tip)
    {
        if (on)
        {
            SetIcon(icon, TrayIcons.Number(text, accent, _lightTaskbar));
            icon.Text = Truncate(tip);
        }
        if (icon.Visible != on) icon.Visible = on;
    }

    private static void SetIcon(NotifyIcon target, Icon icon)
    {
        var old = target.Icon;
        target.Icon = icon;
        old?.Dispose();
    }

    private static string Truncate(string text) => text.Length <= 127 ? text : text[..127];

    // ---------- menu ----------

    private void BuildMenu()
    {
        var old = _menu.Items.Cast<ToolStripItem>().ToList();
        _menu.Items.Clear();
        foreach (var item in old) item.Dispose();
        var s = _store.Snapshot;
        var summary = new ToolStripMenuItem(
            $"CPU {s.CpuTotal:0}%   ·   RAM {Format.Bytes(s.MemInUse)} of {Format.Bytes(s.MemTotal)}"
            + (_store.TemperatureLabel is { } t ? $"   ·   {t}" : "")) { Enabled = false };
        _menu.Items.Add(summary);
        _menu.Items.Add(new ToolStripSeparator());

        _menu.Items.Add(Item("Open Details…", () => _panel.ShowAt(Cursor.Position), bold: true));
        _menu.Items.Add(Item("Show Floating Gauge", () => { if (_floating.Visible) _floating.HideGauge(); else _floating.ShowGauge(); },
            check: _floating.Visible));

        var position = new ToolStripMenuItem("Gauge Position");
        foreach (var corner in Enum.GetValues<Corner>())
            position.DropDownItems.Add(Item(corner.Title(), () => _floating.Corner = corner, check: _floating.Corner == corner));
        _menu.Items.Add(position);

        var numbers = new ToolStripMenuItem("Show Numbers in Taskbar");
        numbers.DropDownItems.Add(Item("CPU %", () => Toggle(() => _settings.NumberCpu = !_settings.NumberCpu), check: _settings.NumberCpu));
        numbers.DropDownItems.Add(Item("Memory in use (GB)", () => Toggle(() => _settings.NumberMemory = !_settings.NumberMemory), check: _settings.NumberMemory));
        numbers.DropDownItems.Add(Item("Temperature (°C)", () => Toggle(() => _settings.NumberTemperature = !_settings.NumberTemperature),
            check: _settings.NumberTemperature, enabled: _settings.TempSource != TempSource.Off));
        _menu.Items.Add(numbers);

        var source = new ToolStripMenuItem("Temperature (optional)");
        foreach (var option in new[] { TempSource.Off, TempSource.Auto, TempSource.Cpu, TempSource.Gpu, TempSource.Ssd, TempSource.Board })
        {
            string label = option.Title();
            if (option is not TempSource.Auto and not TempSource.Off)
                label += _store.Temps?.Value(option) is { } c ? $"   {c:0} °C" : "   (not readable)";
            source.DropDownItems.Add(Item(label, () => _store.SetTempSource(option), check: _settings.TempSource == option));
        }
        _menu.Items.Add(source);

        if (_settings.TempSource != TempSource.Off && _store.Temps?.Cpu is null)
            _menu.Items.Add(Item("Show CPU Temperature…", ShowTemperatureHelp));

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item("Open at Login", ToggleLogin, check: Startup.IsEnabled));
        if (!TemperatureReader.IsElevated)
            _menu.Items.Add(Item("Restart as Administrator", RestartElevated));
        _menu.Items.Add(Item("About PC Vitals", ShowAbout));
        _menu.Items.Add(Item("Quit PC Vitals", ExitThread));
    }

    private void Toggle(Action change)
    {
        change();
        _settings.Save();
        Update();
    }

    private static Font? _boldMenuFont;   // one font for the bold menu item, not a new one each time the menu opens

    private static ToolStripMenuItem Item(string text, Action click, bool check = false, bool enabled = true, bool bold = false)
    {
        var item = new ToolStripMenuItem(text) { Checked = check, Enabled = enabled };
        if (bold) item.Font = _boldMenuFont ??= new Font(item.Font, FontStyle.Bold);
        item.Click += (_, _) => click();
        return item;
    }

    private async void ToggleLogin()
    {
        try
        {
            if (!Startup.IsEnabled)
            {
                Startup.Enable();
                return;
            }
            Startup.Disable();
            if (Startup.LegacyTaskExists && AskToRemoveLegacyTask() && !await Startup.RemoveLegacyTaskAsync())
            {
                TaskDialog.ShowDialog(new TaskDialogPage
                {
                    Caption = "PC Vitals",
                    Heading = "The old task is still there",
                    Text = "Remove it in Task Scheduler (taskschd.msc): Task Scheduler Library → PC Vitals → Delete.",
                    Icon = TaskDialogIcon.Warning,
                });
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Open at Login", ex);
            TaskDialog.ShowDialog(new TaskDialogPage
            {
                Caption = "PC Vitals",
                Heading = "Couldn't change Open at Login",
                Text = ex.Message,
                Icon = TaskDialogIcon.Warning,
            });
        }
    }

    /// <summary>PC Vitals 0.1.0 could start itself as administrator at sign-in through a scheduled task.</summary>
    private static bool AskToRemoveLegacyTask()
    {
        var remove = new TaskDialogButton("Remove task");
        var keep = new TaskDialogButton("Keep it");
        var result = TaskDialog.ShowDialog(new TaskDialogPage
        {
            Caption = "PC Vitals",
            Heading = "Remove the old administrator task?",
            Text = "PC Vitals 0.1.0 set up a scheduled task that starts it as administrator when you sign in. " +
                   "This version doesn't use it: Open at Login now starts PC Vitals as a normal user." +
                   (TemperatureReader.IsElevated ? "" : "\n\nThe task was created as administrator, so Windows asks for permission to remove it."),
            Icon = TaskDialogIcon.Information,
            Buttons = { remove, keep },
            DefaultButton = remove,
        });
        return result == remove;
    }

    private void RestartElevated()
    {
        if (Startup.RestartAsAdministrator()) ExitThread();
    }

    private void ShowTemperatureHelp()
    {
        _panel.HidePanel();
        bool pawn = TemperatureReader.PawnIoInstalled, admin = TemperatureReader.IsElevated;
        var copy = new TaskDialogButton("Copy install command") { AllowCloseDialog = false };
        var restart = new TaskDialogButton("Restart as Administrator") { Enabled = !admin };
        var about = new TaskDialogButton("About PawnIO");
        var page = new TaskDialogPage
        {
            Caption = "PC Vitals",
            Heading = "Show CPU, board and SSD temperatures",
            Text =
                "GPU temperatures come from the graphics driver and work as they are.\n\n" +
                "CPU, motherboard and most SSD sensors sit behind hardware registers that Windows only lets a driver read. " +
                "PC Vitals uses PawnIO for this: a free, open-source, signed driver that LibreHardwareMonitor and FanControl also use.\n\n" +
                $"1.  Install PawnIO{(pawn ? " — installed ✓" : $", in Terminal:\n      {PawnIoCommand}")}\n" +
                $"2.  Restart as Administrator{(admin ? " — running as administrator ✓" : ".")}\n\n" +
                "Restart as Administrator lasts until you quit, so CPU and board temperatures need it again each session. " +
                "Open at Login always starts PC Vitals as a normal user, where GPU temperatures still work.\n\n" +
                "While running as administrator, PC Vitals writes no files: settings you change last until you quit, " +
                "and links are copied rather than opened.",
            Icon = TaskDialogIcon.Information,
            Buttons = { copy, restart, about, TaskDialogButton.Close },
        };
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(PawnIoCommand);
            page.Heading = "Copied. Paste it into Terminal, then restart PC Vitals as administrator.";
        };
        var result = TaskDialog.ShowDialog(page);
        if (result == restart) RestartElevated();
        else if (result == about) OpenUrl("https://pawnio.eu");
    }

    private void ShowAbout()
    {
        string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        version = version.Split('+')[0];
        var site = new TaskDialogButton("Website");
        var log = new TaskDialogButton("Open settings folder");
        var page = new TaskDialogPage
        {
            Caption = "About PC Vitals",
            Heading = $"PC Vitals {version}",
            Text = "A tiny CPU and memory gauge for the Windows taskbar, with optional temperatures. The Windows sibling of Mac Vitals.\n\n" +
                   "Free and open source under the MIT License. Sensor support by LibreHardwareMonitor (MPL-2.0)." +
                   (TemperatureReader.IsElevated
                       ? "\n\nRunning as administrator: settings you change last until you quit (nothing is written to disk), and links are copied instead of opened."
                       : ""),
            Buttons = { site, log, TaskDialogButton.Close },
        };
        var result = TaskDialog.ShowDialog(page);
        if (result == site) OpenUrl(RepoUrl);
        else if (result == log)
        {
            if (!TemperatureReader.IsElevated) Directory.CreateDirectory(Settings.Folder);   // no writes as administrator
            if (Directory.Exists(Settings.Folder)) Open(Settings.Folder);
        }
    }

    /// <summary>
    /// Opens a web link in the browser. As administrator the browser would run elevated too, so the link is
    /// copied to the clipboard instead, with a notification saying so.
    /// </summary>
    private void OpenUrl(string url)
    {
        if (!TemperatureReader.IsElevated)
        {
            Open(url);
            return;
        }
        try { Clipboard.SetText(url); }
        catch (Exception) { }   // clipboard busy: the notification still shows the link
        _gauge.ShowBalloonTip(8000, "Link copied",
            $"{url}\nPC Vitals is running as administrator, so it doesn't open your browser. Paste the link into it.",
            ToolTipIcon.Info);
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { ErrorLog.Write("Open " + target, ex); }
    }

    protected override void ExitThreadCore()
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnThemeChanged;
        foreach (var icon in new[] { _gauge, _cpuNumber, _memoryNumber, _tempNumber })
        {
            icon.Visible = false;   // otherwise Windows leaves a ghost icon until the pointer passes over it
            icon.Icon?.Dispose();
            icon.Dispose();
        }
        _floating.Dispose();
        _panel.Dispose();
        _store.Dispose();
        _menu.Dispose();
        base.ExitThreadCore();
    }
}

/// <summary>A flat menu in the Windows 11 style, light or dark to match the system.</summary>
internal sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    public MenuRenderer() : base(new Colors()) { RoundedEdges = false; }

    private static UiTheme T => UiTheme.Current;

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? T.Text : T.Secondary;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = T.Secondary;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        Draw.HighQuality(g);
        var r = e.ImageRectangle;
        using var pen = new Pen(T.Text, Math.Max(1.5f, r.Height / 9f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
            new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
            new PointF(r.Left + r.Width * 0.78f, r.Top + r.Height * 0.30f),
        });
    }

    private sealed class Colors : ProfessionalColorTable
    {
        private static UiTheme T => UiTheme.Current;
        private static Color Hover => T.Dark ? Color.FromArgb(58, 58, 64) : Color.FromArgb(232, 232, 238);
        public override Color ToolStripDropDownBackground => T.Card;
        public override Color ImageMarginGradientBegin => T.Card;
        public override Color ImageMarginGradientMiddle => T.Card;
        public override Color ImageMarginGradientEnd => T.Card;
        public override Color MenuBorder => T.Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color SeparatorDark => T.Border;
        public override Color SeparatorLight => T.Border;
        public override Color CheckBackground => T.Card;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Hover;
        public override Color ButtonSelectedBorder => Hover;
    }
}
