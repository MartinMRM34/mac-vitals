using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PCVitals;

/// <summary>
/// The compact details panel that opens above the notification area, like a Windows 11 flyout:
/// CPU and memory gauges, a 3-minute history, the memory split, memory load / commit / uptime,
/// temperatures with a source picker, and the busiest apps by CPU or memory.
/// Everything is drawn in logical pixels (96 dpi) and scaled to the monitor it opens on.
/// </summary>
public sealed class DetailsPanel : Form
{
    private const float W = 380, Pad = 16, Gap = 10, CardPad = 12, Radius = 10;
    private const float HeaderH = 42, GaugesH = 144, HistoryH = 128, MemoryH = 108, ChipsH = 62, TempH = 164, TempOffH = 62, AppsH = 214;

    /// <summary>CPU and memory first; the optional temperature card comes last and shrinks to one line when off.</summary>
    private float ContentH => Pad + HeaderH + Gap + GaugesH + Gap + HistoryH + Gap + MemoryH + Gap + ChipsH + Gap + AppsH + Gap + TempCardH + Pad;
    private float TempCardH => _store.Settings.TempSource == TempSource.Off ? TempOffH : TempH;
    private const int AppRows = 7;

    private readonly VitalsStore _store;
    private readonly Action _showTemperatureHelp;
    private readonly List<(RectangleF Rect, Action Click)> _zones = new();
    private float _scale = 1, _scroll;
    private Point _anchor;
    private DateTime _hiddenAt = DateTime.MinValue;
    private UiTheme _t = UiTheme.Current;
    private Fonts _f = new();

    public DetailsPanel(VitalsStore store, Action showTemperatureHelp)
    {
        _store = store;
        _showTemperatureHelp = showTemperatureHelp;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        Text = "PC Vitals";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        store.Updated += OnUpdated;
    }

    // ---------- showing and hiding ----------

    /// <summary>Opens the panel above the click point, or closes it if it is open.</summary>
    public void Toggle(Point anchor)
    {
        if (Visible) { HidePanel(); return; }
        // A click on the tray icon first deactivates (and hides) the panel, then arrives here: don't reopen it.
        if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 350) return;
        ShowAt(anchor);
    }

    public void ShowAt(Point anchor)
    {
        _anchor = anchor;
        _t = UiTheme.Current;
        BackColor = _t.Background;
        _scroll = 0;
        _store.WantsProcesses = true;
        Place();
        Show();
        Activate();
        ApplyChrome();
    }

    public void HidePanel()
    {
        if (!Visible) return;
        Hide();
        _hiddenAt = DateTime.Now;
        _store.WantsProcesses = false;
    }

    private void Place()
    {
        _scale = Native.ScaleAt(_anchor);
        _f.Dispose();
        _f = new Fonts();
        var screen = Screen.FromPoint(_anchor);
        var wa = screen.WorkingArea;
        var b = screen.Bounds;
        int margin = (int)(12 * _scale);
        int w = (int)Math.Round(W * _scale);
        int h = (int)Math.Min(Math.Round(ContentH * _scale), wa.Height - 2 * margin);

        int x = Math.Clamp(_anchor.X - w / 2, wa.Left + margin, wa.Right - w - margin);
        int y = wa.Bottom - h - margin;                   // taskbar at the bottom (Windows 11's only option)
        if (wa.Top > b.Top) y = wa.Top + margin;          // taskbar at the top (Windows 10)
        if (wa.Left > b.Left) x = wa.Left + margin;       // taskbar on the left
        if (wa.Right < b.Right) x = wa.Right - w - margin;
        Bounds = new Rectangle(x, y, w, h);
    }

    private void ApplyChrome()
    {
        Native.SetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, Native.DWMWCP_ROUND);
        Native.SetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, _t.Dark ? 1 : 0);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HidePanel();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) HidePanel();
        base.OnKeyDown(e);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;   // we size ourselves from the anchor's monitor
        if (Visible) Place();
        Invalidate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(); return; }
        base.OnFormClosing(e);
    }

    private void OnUpdated()
    {
        if (Visible) Invalidate();
    }

    // ---------- input ----------

    private PointF ToLogical(Point p) => new(p.X / _scale, p.Y / _scale + _scroll);

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        var p = ToLogical(e.Location);
        foreach (var (rect, click) in _zones)
            if (rect.Contains(p)) { click(); Invalidate(); return; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = ToLogical(e.Location);
        Cursor = _zones.Any(z => z.Rect.Contains(p)) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float visible = ClientSize.Height / _scale;
        float max = Math.Max(0, ContentH - visible);
        _scroll = Math.Clamp(_scroll - e.Delta / 120f * 48, 0, max);
        Invalidate();
    }

    // ---------- drawing ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_t.Background);
        Draw.HighQuality(g);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.ScaleTransform(_scale, _scale);
        g.TranslateTransform(0, -_scroll);
        _zones.Clear();

        var s = _store.Snapshot;
        float x = Pad, w = W - 2 * Pad, y = Pad;

        // Header
        Write(g, "PC Vitals", _f.Title, _t.Text, new RectangleF(x, y, w, 22));
        Write(g, _store.Machine, _f.Small, _t.Secondary, new RectangleF(x, y + 23, w, 16), trim: true);
        if (TemperatureReader.IsElevated)
            Write(g, "Administrator", _f.Small, _t.Tertiary, new RectangleF(x, y + 3, w, 16), StringAlignment.Far);
        y += HeaderH + Gap;

        // Gauges
        float half = (w - Gap) / 2;
        GaugeCard(g, new RectangleF(x, y, half, GaugesH), "CPU", s.CpuTotal / 100, _t.Accent(Palette.Cpu),
            $"{s.CpuTotal:0}%", $"{s.CpuUser:0}% user · {s.CpuSystem:0}% system");
        GaugeCard(g, new RectangleF(x + half + Gap, y, half, GaugesH), "Memory", s.MemUsedFraction, _t.Accent(Palette.Memory),
            Format.Bytes(s.MemInUse), $"of {Format.Bytes(s.MemTotal)} in use");
        y += GaugesH + Gap;

        HistoryCard(g, new RectangleF(x, y, w, HistoryH));
        y += HistoryH + Gap;

        MemoryCard(g, new RectangleF(x, y, w, MemoryH), s);
        y += MemoryH + Gap;

        float third = (w - 2 * Gap) / 3;
        double available = s.MemTotal == 0 ? 0 : (double)s.MemAvailable / s.MemTotal;
        Chip(g, new RectangleF(x, y, third, ChipsH), "Memory load", s.MemoryLabel, s.MemoryLevel, $"{available * 100:0}% available");
        double commit = s.CommitLimit == 0 ? 0 : (double)s.CommitUsed / s.CommitLimit;
        Chip(g, new RectangleF(x + third + Gap, y, third, ChipsH), "Committed", Format.Bytes(s.CommitUsed),
            commit > 0.9 ? Level.Hot : commit > 0.75 ? Level.Warm : Level.Ok, $"of {Format.Bytes(s.CommitLimit)}");
        Chip(g, new RectangleF(x + 2 * (third + Gap), y, third, ChipsH), "Uptime", Format.Uptime(s.Uptime), null, $"{s.ProcessCount} processes");
        y += ChipsH + Gap;

        AppsCard(g, new RectangleF(x, y, w, AppsH), s);
        y += AppsH + Gap;

        if (_store.Settings.TempSource == TempSource.Off) TemperatureOffCard(g, new RectangleF(x, y, w, TempOffH));
        else TemperatureCard(g, new RectangleF(x, y, w, TempH));

        // A hint that there is more below when the screen is too short for the whole panel.
        float visible = ClientSize.Height / _scale;
        if (ContentH - visible - _scroll > 1)
        {
            var bottom = _scroll + visible;
            using var fade = new LinearGradientBrush(new RectangleF(0, bottom - 28, W, 28), Color.FromArgb(0, _t.Background), _t.Background, 90f);
            g.FillRectangle(fade, 0, bottom - 28, W, 28);
        }
    }

    private void Card(Graphics g, RectangleF r, string title, out RectangleF inner)
    {
        Draw.FillRounded(g, r, Radius, _t.Card);
        Write(g, title.ToUpperInvariant(), _f.Caps, _t.Secondary, new RectangleF(r.X + CardPad, r.Y + CardPad - 1, r.Width - 2 * CardPad, 16));
        inner = new RectangleF(r.X + CardPad, r.Y + CardPad + 24, r.Width - 2 * CardPad, r.Height - 2 * CardPad - 24);
    }

    private void GaugeCard(Graphics g, RectangleF r, string title, double fraction, Color color, string value, string detail)
    {
        Draw.FillRounded(g, r, Radius, _t.Card);
        Write(g, title.ToUpperInvariant(), _f.Caps, _t.Secondary, new RectangleF(r.X + CardPad, r.Y + CardPad - 1, r.Width, 16));
        float d = 88;
        var ring = new RectangleF(r.X + (r.Width - d) / 2, r.Y + 30, d, d);
        Draw.Ring(g, ring, fraction, color, 9, _t.Track);
        Write(g, value, _f.Value, _t.Text, new RectangleF(ring.X - 20, ring.Y + d / 2 - 12, d + 40, 24), StringAlignment.Center);
        Write(g, detail, _f.Small, _t.Secondary, new RectangleF(r.X + 4, r.Bottom - CardPad - 12, r.Width - 8, 16), StringAlignment.Center, trim: true);
    }

    private void HistoryCard(Graphics g, RectangleF r)
    {
        Card(g, r, "Last 3 minutes", out var inner);
        // Legend on the title row
        float lx = r.Right - CardPad;
        foreach (var (label, color) in new[] { ("Memory", _t.Accent(Palette.Memory)), ("CPU", _t.Accent(Palette.Cpu)) })
        {
            float tw = Measure(g, label, _f.Small);
            lx -= tw;
            Write(g, label, _f.Small, _t.Secondary, new RectangleF(lx, r.Y + CardPad - 1, tw + 2, 16));
            lx -= 10;
            Draw.Dot(g, new PointF(lx + 3, r.Y + CardPad + 7), 7, color);
            lx -= 10;
        }

        var chart = new RectangleF(inner.X + 24, inner.Y + 2, inner.Width - 24, inner.Height - 4);
        using (var grid = new Pen(_t.Track, 1) { DashStyle = DashStyle.Dot })
        {
            foreach (var v in new[] { 0, 50, 100 })
            {
                float gy = chart.Bottom - chart.Height * v / 100f;
                g.DrawLine(grid, chart.X, gy, chart.Right, gy);
                Write(g, v.ToString(), _f.Tiny, _t.Tertiary, new RectangleF(inner.X - 4, gy - 7, 24, 14), StringAlignment.Far);
            }
        }

        var history = _store.History;
        if (history.Count < 2) return;
        float step = chart.Width / (VitalsStore.HistoryLength - 1);
        float startX = chart.Right - step * (history.Count - 1);
        PointF[] Line(Func<HistoryPoint, double> value) => history
            .Select((p, i) => new PointF(startX + i * step, chart.Bottom - chart.Height * (float)Math.Clamp(value(p), 0, 100) / 100))
            .ToArray();

        var memory = Line(p => p.Memory);
        using (var area = new GraphicsPath())
        {
            area.AddLines(memory);
            area.AddLine(memory[^1].X, memory[^1].Y, memory[^1].X, chart.Bottom);
            area.AddLine(memory[^1].X, chart.Bottom, memory[0].X, chart.Bottom);
            area.CloseFigure();
            using var fill = new SolidBrush(Draw.Alpha(_t.Accent(Palette.Memory), 0.14));
            g.FillPath(fill, area);
        }
        using (var pen = Draw.RoundPen(_t.Accent(Palette.Memory), 1.6f)) g.DrawLines(pen, memory);
        using (var pen = Draw.RoundPen(_t.Accent(Palette.Cpu), 1.6f)) g.DrawLines(pen, Line(p => p.Cpu));
    }

    private void MemoryCard(Graphics g, RectangleF r, Snapshot s)
    {
        Card(g, r, "Memory", out var inner);
        var bar = new RectangleF(inner.X, inner.Y, inner.Width, 10);
        using (var clip = Draw.RoundedRect(bar, 5))
        {
            var state = g.Save();
            g.SetClip(clip);
            using (var track = new SolidBrush(_t.Track)) g.FillRectangle(track, bar);
            float bx = bar.X;
            foreach (var (bytes, color) in new[] { (s.MemInUse, Palette.Memory), (s.MemModified, Palette.Modified), (s.MemStandby, Palette.Standby) })
            {
                float bw = s.MemTotal == 0 ? 0 : bar.Width * (float)((double)bytes / s.MemTotal);
                using var b = new SolidBrush(_t.Accent(color));
                g.FillRectangle(b, bx, bar.Y, bw, bar.Height);
                bx += bw;
            }
            g.Restore(state);
        }

        float col = (inner.Width - 20) / 2;
        float ry = bar.Bottom + 12;
        Ledger(g, new RectangleF(inner.X, ry, col, 18), "In use", s.MemInUse, _t.Accent(Palette.Memory));
        Ledger(g, new RectangleF(inner.X + col + 20, ry, col, 18), "Modified", s.MemModified, _t.Accent(Palette.Modified));
        Ledger(g, new RectangleF(inner.X, ry + 22, col, 18), "Cached", s.MemStandby, _t.Accent(Palette.Standby));
        Ledger(g, new RectangleF(inner.X + col + 20, ry + 22, col, 18), "Free", s.MemFree, _t.Track);
    }

    private void Ledger(Graphics g, RectangleF r, string label, ulong value, Color color)
    {
        Draw.FillRounded(g, new RectangleF(r.X, r.Y + 5, 8, 8), 2, color);
        Write(g, label, _f.Body, _t.Secondary, new RectangleF(r.X + 14, r.Y, r.Width - 14, r.Height));
        Write(g, Format.Bytes(value), _f.Body, _t.Text, r, StringAlignment.Far);
    }

    private void Chip(Graphics g, RectangleF r, string title, string value, Level? level, string hint)
    {
        Draw.FillRounded(g, r, Radius, _t.Card);
        Write(g, title.ToUpperInvariant(), _f.Tiny, _t.Secondary, new RectangleF(r.X + 10, r.Y + 8, r.Width - 14, 14), trim: true);
        float vx = r.X + 10;
        if (level is { } l)
        {
            Draw.Dot(g, new PointF(vx + 4, r.Y + 32), 8, Palette.For(l));
            vx += 14;
        }
        Write(g, value, _f.BodyBold, _t.Text, new RectangleF(vx, r.Y + 22, r.Right - vx - 6, 20), trim: true);
        Write(g, hint, _f.Tiny, _t.Secondary, new RectangleF(r.X + 10, r.Y + 42, r.Width - 14, 14), trim: true);
    }

    /// <summary>Temperatures are off (the default): one quiet line with a way to turn them on.</summary>
    private void TemperatureOffCard(Graphics g, RectangleF r)
    {
        Card(g, r, "Temperature · optional", out var inner);
        var link = new RectangleF(inner.X, inner.Y - 2, inner.Width, 18);
        Write(g, "Off. Turn on for GPU temps; CPU and board need admin…", _f.Small, _t.Accent(Palette.Warm), link, trim: true);
        _zones.Add((link, () => { _store.SetTempSource(TempSource.Auto); Place(); }));
    }

    private void TemperatureCard(Graphics g, RectangleF r)
    {
        Card(g, r, "Temperature", out var inner);
        var settings = _store.Settings;
        var temps = _store.Temps;
        var active = _store.ActiveSource;

        // The chosen reading, top right
        string headline = settings.TempSource == TempSource.Off ? "Off" : _store.TemperatureLabel ?? "—";
        var headColor = _store.Temperature is { } t ? Palette.For(TempSourceInfo.LevelFor(active, t)) : _t.Secondary;
        if (_store.Temperature is not null && !_t.Dark) headColor = Palette.OnLight(headColor);
        string sourceName = settings.TempSource == TempSource.Auto && _store.Temperature is not null ? $"{active.Title()} · " : "";
        float hw = Measure(g, headline, _f.BodyBold);
        Write(g, headline, _f.BodyBold, headColor, new RectangleF(r.Right - CardPad - hw - 2, r.Y + CardPad - 3, hw + 4, 20), StringAlignment.Far);
        if (sourceName.Length > 0)
            Write(g, sourceName.TrimEnd(' ', '·'), _f.Small, _t.Secondary, new RectangleF(r.X, r.Y + CardPad, r.Width - CardPad - hw - 10, 16), StringAlignment.Far);

        // Source picker
        var options = new[] { TempSource.Auto, TempSource.Cpu, TempSource.Gpu, TempSource.Ssd, TempSource.Board, TempSource.Off };
        Segmented(g, new RectangleF(inner.X, inner.Y - 2, inner.Width, 24),
            options.Select(o => (o.Title(), settings.TempSource == o, (Action)(() => { _store.SetTempSource(o); Place(); }))).ToArray());

        // The four sensors, two per row
        float col = (inner.Width - 20) / 2;
        float ry = inner.Y + 32;
        for (int i = 0; i < TempSourceInfo.Sensors.Length; i++)
        {
            var source = TempSourceInfo.Sensors[i];
            var cell = new RectangleF(inner.X + (i % 2) * (col + 20), ry + (i / 2) * 22, col, 18);
            double? value = temps?.Value(source);
            var dot = value is { } v ? Palette.For(TempSourceInfo.LevelFor(source, v)) : _t.Track;
            Draw.Dot(g, new PointF(cell.X + 4, cell.Y + 9), 8, dot);
            bool chosen = settings.TempSource != TempSource.Off && active == source;
            Write(g, source.Title(), chosen ? _f.BodyBold : _f.Body, chosen ? _t.Text : _t.Secondary, new RectangleF(cell.X + 14, cell.Y, 60, 18));
            Write(g, value is { } c ? $"{c:0} °C" : "—", _f.Body, value is null ? _t.Tertiary : _t.Text, cell, StringAlignment.Far);
        }

        float line = ry + 48;
        if (temps?.Fans is { Count: > 0 } fans)
        {
            string text = "Fans  " + string.Join("  ·  ", fans.Take(3).Select(f => $"{f.Name} {f.Rpm:#,0}")) + " rpm";
            Write(g, text, _f.Small, _t.Secondary, new RectangleF(inner.X, line, inner.Width, 16), trim: true);
        }
        line += 18;

        string? hint = null;
        if (temps is null) hint = _store.SensorsUnavailable ? "Sensors unavailable. Trying again later." : "Reading sensors…";
        else if (temps.Cpu is null) hint = "CPU, board and SSD sensors need PawnIO and admin rights. How to turn on…";
        if (hint is not null)
        {
            bool link = hint.EndsWith("…") && temps is not null;
            var rect = new RectangleF(inner.X, line, inner.Width, 16);
            Write(g, hint, _f.Small, link ? _t.Accent(Palette.Warm) : _t.Tertiary, rect, trim: true);
            if (link) _zones.Add((rect, _showTemperatureHelp));
        }
    }

    private void AppsCard(Graphics g, RectangleF r, Snapshot s)
    {
        Card(g, r, "Top apps", out var inner);
        bool byMemory = _store.Settings.SortByMemory;
        void Sort(bool memory) { _store.Settings.SortByMemory = memory; _store.Settings.Save(); }
        Segmented(g, new RectangleF(r.Right - CardPad - 140, r.Y + CardPad - 5, 140, 22),
            new[] { ("CPU", !byMemory, (Action)(() => Sort(false))), ("Memory", byMemory, (Action)(() => Sort(true))) });

        var rows = (byMemory ? s.Processes.OrderByDescending(p => p.Memory) : s.Processes.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Memory))
            .Take(AppRows).ToList();
        float ry = inner.Y + 2;
        if (rows.Count == 0)
            Write(g, "Reading processes…", _f.Body, _t.Secondary, new RectangleF(inner.X, ry, inner.Width, 18));

        double top = Math.Max(byMemory ? rows.FirstOrDefault()?.Memory ?? 1 : rows.FirstOrDefault()?.Cpu ?? 1, 0.0001);
        var accent = _t.Accent(byMemory ? Palette.Memory : Palette.Cpu);
        foreach (var row in rows)
        {
            double value = byMemory ? row.Memory : row.Cpu;
            string name = row.Count > 1 ? $"{row.Name} ({row.Count})" : row.Name;
            Write(g, name, _f.Body, _t.Text, new RectangleF(inner.X, ry, inner.Width - 150, 18), trim: true);
            var track = new RectangleF(inner.Right - 136, ry + 7, 70, 5);
            Draw.FillRounded(g, track, 2.5f, _t.Track);
            Draw.FillRounded(g, new RectangleF(track.X, track.Y, Math.Max(5, 70 * (float)(value / top)), 5), 2.5f, accent);
            Write(g, byMemory ? Format.Bytes(row.Memory) : $"{row.Cpu:0.0}%", _f.Small, _t.Secondary,
                new RectangleF(inner.Right - 62, ry + 1, 62, 18), StringAlignment.Far);
            ry += 20;
        }
        Write(g, "Every process, grouped by name. CPU is a share of all cores.", _f.Tiny, _t.Tertiary,
            new RectangleF(inner.X, r.Bottom - CardPad - 13, inner.Width, 14), trim: true);
    }

    private void Segmented(Graphics g, RectangleF r, (string Label, bool Selected, Action Click)[] items)
    {
        Draw.FillRounded(g, r, 6, _t.Track);
        float w = r.Width / items.Length;
        for (int i = 0; i < items.Length; i++)
        {
            var seg = new RectangleF(r.X + i * w, r.Y, w, r.Height);
            if (items[i].Selected) Draw.FillRounded(g, RectangleF.Inflate(seg, -2, -2), 5, _t.Dark ? Color.FromArgb(78, 78, 86) : Color.White);
            Write(g, items[i].Label, items[i].Selected ? _f.SmallBold : _f.Small, items[i].Selected ? _t.Text : _t.Secondary,
                new RectangleF(seg.X, seg.Y + (seg.Height - 16) / 2, seg.Width, 16), StringAlignment.Center);
            _zones.Add((seg, items[i].Click));
        }
    }

    // ---------- text ----------

    private static readonly StringFormat Near = Make(StringAlignment.Near), Center = Make(StringAlignment.Center), Far = Make(StringAlignment.Far);

    private static StringFormat Make(StringAlignment alignment) => new(StringFormat.GenericTypographic)
    {
        Alignment = alignment,
        LineAlignment = StringAlignment.Near,
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
    };

    private static void Write(Graphics g, string text, Font font, Color color, RectangleF rect,
        StringAlignment align = StringAlignment.Near, bool trim = false)
    {
        using var brush = new SolidBrush(color);
        var format = align switch { StringAlignment.Center => Center, StringAlignment.Far => Far, _ => Near };
        g.DrawString(text, font, brush, rect, format);
    }

    private static float Measure(Graphics g, string text, Font font) =>
        g.MeasureString(text, font, PointF.Empty, Near).Width;

    /// <summary>Fonts in logical pixels; the Graphics transform scales them to the monitor.</summary>
    private sealed class Fonts : IDisposable
    {
        public readonly Font Title = new("Segoe UI Semibold", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font Value = new("Segoe UI Semibold", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font Caps = new("Segoe UI Semibold", 11, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font Body = new("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font BodyBold = new("Segoe UI Semibold", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font Small = new("Segoe UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font SmallBold = new("Segoe UI Semibold", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        public readonly Font Tiny = new("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Pixel);

        public void Dispose()
        {
            foreach (var f in new[] { Title, Value, Caps, Body, BodyBold, Small, SmallBold, Tiny }) f.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _store.Updated -= OnUpdated;
            _f.Dispose();
        }
        base.Dispose(disposing);
    }
}
