using System.Drawing.Imaging;

namespace PCVitals;

/// <summary>
/// The floating gauge, in one of two styles: the orb (outer ring CPU, inner ring memory, centre dot green / blue /
/// red), or a pill like the Mac menu bar item (a small two-ring gauge followed by "18% · 15.4G · 45°").
/// A borderless, always-on-top, click-through layered window in one corner of the main screen.
/// It fades away while the pointer is over it, like the Mac version.
/// </summary>
public sealed class FloatingGauge : Form
{
    private const float PanelSize = 84;   // logical px; the 64 px orb sits inside with room for its shadow
    private const float OrbSize = 64;

    // The pill, in logical px: 26 tall like a roomy menu bar, with a margin around it for its shadow.
    private const float PillHeight = 26, PillMargin = 7, PillPadding = 9, PillGauge = 18, PillGap = 6, PillFont = 12.5f;

    private readonly VitalsStore _store;
    private readonly System.Windows.Forms.Timer _hover = new() { Interval = 40 };
    private readonly System.Windows.Forms.Timer _topmost = new() { Interval = 3000 };
    private double _cpu, _memory;           // drawn values, eased toward the real ones
    private double _cpuTarget, _memoryTarget;
    private int _alpha = 255, _alphaTarget = 255;
    private float _scale = 1;

    public FloatingGauge(VitalsStore store)
    {
        _store = store;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "PC Vitals gauge";
        _hover.Tick += (_, _) => Animate();
        _topmost.Tick += (_, _) => KeepOnTop();
        store.Updated += OnUpdated;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW
                        | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Corner Corner
    {
        get => _store.Settings.Corner;
        set { _store.Settings.Corner = value; _store.Settings.Save(); Place(); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public GaugeStyle Style
    {
        get => _store.Settings.GaugeStyle;
        set { _store.Settings.GaugeStyle = value; _store.Settings.Save(); if (Visible) Place(); }
    }

    public void ShowGauge()
    {
        _store.Settings.ShowGauge = true;
        _store.Settings.Save();
        if (!Visible) Show();
        Place();
        _hover.Start();
        _topmost.Start();
    }

    public void HideGauge()
    {
        _store.Settings.ShowGauge = false;
        _store.Settings.Save();
        _hover.Stop();
        _topmost.Stop();
        Hide();
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (IsHandleCreated) BeginInvoke(Place);
    }

    /// <summary>Pins the gauge to the chosen corner of the main screen's work area (clear of the taskbar).</summary>
    private void Place()
    {
        var area = (Screen.PrimaryScreen ?? Screen.AllScreens[0]).WorkingArea;
        _scale = Native.ScaleAt(new Point(area.Left + area.Width / 2, area.Top + area.Height / 2));
        var size = WindowSize();
        int inset = (int)Math.Round((Style == GaugeStyle.Pill ? 4 : 2) * _scale);
        int x = Corner is Corner.TopLeft or Corner.BottomLeft ? area.Left + inset : area.Right - size.Width - inset;
        int y = Corner is Corner.BottomLeft or Corner.BottomRight ? area.Bottom - size.Height - inset : area.Top + inset;
        Bounds = new Rectangle(new Point(x, y), size);
        Render();
    }

    /// <summary>The window size for the current style. The pill's width follows the shape of its text, not its digits.</summary>
    private Size WindowSize()
    {
        if (Style != GaugeStyle.Pill)
        {
            int side = (int)Math.Round(PanelSize * _scale);
            return new Size(side, side);
        }
        string shape = new(PillText().Select(ch => char.IsAsciiDigit(ch) ? '0' : ch).ToArray());
        float width = PillMargin * 2 + PillPadding * 2 + PillGauge + PillGap + TextWidth(shape) / _scale;
        return new Size((int)Math.Ceiling(width * _scale), (int)Math.Ceiling((PillHeight + PillMargin * 2) * _scale));
    }

    /// <summary>The Mac menu bar's numbers: "18% · 15.4G", plus " · 45°" (or " · GPU 45°") while a temperature is on.</summary>
    private string PillText()
    {
        var s = _store.Snapshot;
        string text = $"{Math.Round(s.CpuTotal):0}% · {Format.Gigabytes(s.MemInUse)}G";
        if (_store.Settings.TempSource != TempSource.Off && _store.Temperature is { } t)
            text += _store.ActiveSource == TempSource.Cpu ? $" · {t:0}°" : $" · {_store.ActiveSource.Title()} {t:0}°";
        return text;
    }

    private Font? _pillFont;
    private float _pillFontScale;

    private Font PillFontAt(float scale)
    {
        if (_pillFont is null || _pillFontScale != scale)
        {
            _pillFont?.Dispose();
            _pillFont = new Font("Segoe UI Semibold", PillFont * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _pillFontScale = scale;
        }
        return _pillFont;
    }

    private bool _placing;
    private string? _measuredShape;
    private float _measuredScale, _measuredWidth;

    /// <summary>Measured with the same text rendering as <see cref="DrawPill"/>, and only when the text's shape or the
    /// scale changes (this runs on every animation frame).</summary>
    private float TextWidth(string text)
    {
        if (text == _measuredShape && _scale == _measuredScale) return _measuredWidth;
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        _measuredWidth = g.MeasureString(text, PillFontAt(_scale), PointF.Empty, StringFormat.GenericTypographic).Width;
        _measuredShape = text;
        _measuredScale = _scale;
        return _measuredWidth;
    }

    private void OnUpdated()
    {
        _cpuTarget = _store.Snapshot.CpuTotal / 100;
        _memoryTarget = _store.Snapshot.MemUsedFraction;
        if (Visible) Render();
    }

    /// <summary>Eases the rings toward new values and fades on hover. Runs at 25 fps but only redraws when something moved.</summary>
    private void Animate()
    {
        var inner = Bounds;
        inner.Inflate(-(int)(8 * _scale), -(int)(8 * _scale));
        _alphaTarget = inner.Contains(Cursor.Position) ? 20 : 255;

        bool changed = false;
        if (_alpha != _alphaTarget)
        {
            int step = 60;
            _alpha = _alpha < _alphaTarget ? Math.Min(_alphaTarget, _alpha + step) : Math.Max(_alphaTarget, _alpha - step);
            changed = true;
        }
        if (Math.Abs(_cpu - _cpuTarget) > 0.002 || Math.Abs(_memory - _memoryTarget) > 0.002)
        {
            _cpu += (_cpuTarget - _cpu) * 0.25;
            _memory += (_memoryTarget - _memory) * 0.25;
            changed = true;
        }
        if (changed) Render();
    }

    private void KeepOnTop()
    {
        if (Visible) Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private void Render()
    {
        if (!IsHandleCreated || Width <= 0) return;
        if (!_placing && WindowSize() != Size)
        {
            // The pill's text got a digit longer or shorter, or the style changed. Place renders again, once: if
            // Windows won't give the window that exact size, draw into the size it has rather than loop.
            _placing = true;
            try { Place(); } finally { _placing = false; }
            return;
        }
        using var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Draw.HighQuality(g);
            g.Clear(Color.Transparent);
            if (Style == GaugeStyle.Pill)
            {
                float m = PillMargin * _scale;
                DrawPill(g, new RectangleF(m, m, Width - 2 * m, PillHeight * _scale), _scale, _cpu, _memory, _store.Level,
                    PillText(), PillFontAt(_scale));
            }
            else
            {
                float orb = OrbSize * _scale;
                var rect = new RectangleF((Width - orb) / 2f, (Height - orb) / 2f, orb, orb);
                DrawOrb(g, rect, _cpu, _memory, _store.Level, shadow: true);
            }
        }
        Push(bmp, (byte)_alpha);
    }

    /// <summary>
    /// The Mac menu bar item as a floating pill: a dark rounded bar holding the two-ring gauge (outer CPU, inner
    /// memory, white like the menu bar's template image) and the numbers. A dot in the gauge shows warm or hot.
    /// </summary>
    public static void DrawPill(Graphics g, RectangleF pill, float k, double cpu, double memory, Level level, string text, Font font)
    {
        float radius = pill.Height / 2;
        for (int i = 5; i >= 1; i--)   // soft shadow, a little lower than the pill
        {
            var spread = RectangleF.Inflate(pill, i * k * 0.9f, i * k * 0.9f);
            spread.Offset(0, 1.5f * k);
            Draw.FillRounded(g, spread, spread.Height / 2, Color.FromArgb((int)(8 + (5 - i) * 3), 0, 0, 0));
        }
        Draw.FillRounded(g, pill, radius, Color.FromArgb(232, 24, 24, 28));
        using (var path = Draw.RoundedRect(RectangleF.Inflate(pill, -0.5f, -0.5f), radius - 0.5f))
        using (var border = new Pen(Color.FromArgb(36, 255, 255, 255), Math.Max(1, 0.5f * k)))
            g.DrawPath(border, path);

        // Gauge, on the Mac's 18-point grid: 270° arcs from the lower left, 2.2 wide, tracks at 28 %.
        var c = new PointF(pill.X + (PillPadding + PillGauge / 2) * k, pill.Y + pill.Height / 2);
        void Arc(float r, double fraction, double alpha)
        {
            float sweep = 270f * (float)Math.Clamp(fraction, 0, 1);
            if (sweep < 0.5f) return;
            using var pen = Draw.RoundPen(Draw.Alpha(Color.White, alpha), 2.2f * k);
            g.DrawArc(pen, c.X - r * k, c.Y - r * k, 2 * r * k, 2 * r * k, 135, sweep);
        }
        Arc(7.4f, 1, 0.28);
        Arc(3.9f, 1, 0.28);
        Arc(7.4f, cpu, 1);
        Arc(3.9f, memory, 1);
        if (level != Level.Ok) Draw.Dot(g, c, 3.2f * k, Palette.For(level));

        // Numbers, vertically centred on the digits' ink rather than the font's line box.
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;   // no ClearType on a layered window
        float x = pill.X + (PillPadding + PillGauge + PillGap) * k;
        float cap = font.Size * 0.70f;   // Segoe UI digit height is about 70 % of the em
        float ascent = font.Size * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetEmHeight(font.Style);
        float y = MathF.Round(c.Y + cap / 2 - ascent);
        using (var brush = new SolidBrush(Color.FromArgb(242, 255, 255, 255)))
            g.DrawString(text, font, brush, MathF.Round(x), y, StringFormat.GenericTypographic);
        g.TextRenderingHint = hint;
    }

    /// <summary>Draws the orb into <paramref name="orb"/>, scaled from the Mac's 64-point design.</summary>
    public static void DrawOrb(Graphics g, RectangleF orb, double cpu, double memory, Level level, bool shadow)
    {
        float k = orb.Width / OrbSize;
        var c = new PointF(orb.X + orb.Width / 2, orb.Y + orb.Height / 2);

        if (shadow)
        {
            for (int i = 7; i >= 1; i--)
            {
                float grow = i * k;
                using var b = new SolidBrush(Color.FromArgb((int)(10 + (7 - i) * 2.5), 0, 0, 0));
                g.FillEllipse(b, orb.X - grow / 2, orb.Y - grow / 2 + 3 * k, orb.Width + grow, orb.Height + grow);
            }
        }

        using (var disc = new SolidBrush(Color.FromArgb(232, 24, 24, 28))) g.FillEllipse(disc, orb);
        var track = Color.FromArgb(33, 255, 255, 255);
        RectangleF Square(float d) => new(c.X - d * k / 2, c.Y - d * k / 2, d * k, d * k);
        Draw.Ring(g, Square(48), cpu, Palette.Cpu, 5.5f * k, track);
        Draw.Ring(g, Square(30), memory, Palette.Memory, 5.5f * k, track);
        var dot = Palette.For(level);
        Draw.Dot(g, c, 13 * k, Draw.Alpha(dot, 0.28));
        Draw.Dot(g, c, 7.2f * k, dot);
        using var border = new Pen(Color.FromArgb(36, 255, 255, 255), Math.Max(1, 0.5f * k));
        g.DrawEllipse(border, RectangleF.Inflate(orb, -0.5f, -0.5f));
    }

    /// <summary>Hands the bitmap to Windows with per-pixel alpha (UpdateLayeredWindow).</summary>
    private void Push(Bitmap bmp, byte opacity)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        IntPtr memory = Native.CreateCompatibleDC(screen);
        IntPtr hBitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            old = Native.SelectObject(memory, hBitmap);
            var size = new Native.SIZE(bmp.Width, bmp.Height);
            var source = new Native.POINT(0, 0);
            var target = new Native.POINT(Left, Top);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = opacity,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            Native.UpdateLayeredWindow(Handle, screen, ref target, ref size, memory, ref source, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.ReleaseDC(IntPtr.Zero, screen);
            if (hBitmap != IntPtr.Zero)
            {
                Native.SelectObject(memory, old);
                Native.DeleteObject(hBitmap);
            }
            Native.DeleteDC(memory);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _store.Updated -= OnUpdated;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _hover.Dispose();
            _topmost.Dispose();
            _pillFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
