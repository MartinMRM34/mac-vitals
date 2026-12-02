using System.Drawing.Imaging;

namespace PCVitals;

/// <summary>
/// The floating gauge: outer ring CPU, inner ring memory, centre dot green / blue / red.
/// A borderless, always-on-top, click-through layered window in one corner of the main screen.
/// It fades away while the pointer is over it, like the Mac version.
/// </summary>
public sealed class FloatingGauge : Form
{
    private const float PanelSize = 84;   // logical px; the 64 px orb sits inside with room for its shadow
    private const float OrbSize = 64;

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
        int size = (int)Math.Round(PanelSize * _scale);
        int inset = (int)Math.Round(2 * _scale);
        int x = Corner is Corner.TopLeft or Corner.BottomLeft ? area.Left + inset : area.Right - size - inset;
        int y = Corner is Corner.BottomLeft or Corner.BottomRight ? area.Bottom - size - inset : area.Top + inset;
        Bounds = new Rectangle(x, y, size, size);
        Render();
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
        using var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Draw.HighQuality(g);
            g.Clear(Color.Transparent);
            float orb = OrbSize * _scale;
            var rect = new RectangleF((Width - orb) / 2f, (Height - orb) / 2f, orb, orb);
            DrawOrb(g, rect, _cpu, _memory, _store.Level, shadow: true);
        }
        Push(bmp, (byte)_alpha);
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
        }
        base.Dispose(disposing);
    }
}
