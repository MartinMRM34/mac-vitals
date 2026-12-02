using System.Drawing.Drawing2D;

namespace PCVitals;

/// <summary>Draws PC Vitals' one notification-area icon, the two-ring gauge, and the app icon.</summary>
public static class TrayIcons
{
    public static int IconSize => Math.Max(16, SystemInformation.SmallIconSize.Width);

    /// <summary>
    /// Two 270° arcs (CPU outside, memory inside) in the taskbar's text colour, like the Mac menu bar icon.
    /// A small coloured dot appears in the middle only when something is warm or hot.
    /// </summary>
    public static Icon Gauge(double cpu, double memory, Level level, bool lightTaskbar)
    {
        int size = IconSize;
        float s = size / 18f;   // drawn on the Mac's 18-point grid
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Draw.HighQuality(g);
            g.Clear(Color.Transparent);
            var ink = lightTaskbar ? Color.Black : Color.White;
            var c = new PointF(size / 2f, size / 2f);
            void Arc(float radius, double fraction, double alpha)
            {
                float sweep = 270f * (float)Math.Clamp(fraction, 0, 1);
                if (sweep < 0.5f) return;
                using var pen = Draw.RoundPen(Draw.Alpha(ink, alpha), 2.2f * s);
                g.DrawArc(pen, c.X - radius, c.Y - radius, radius * 2, radius * 2, 135, sweep);
            }
            // Tracks strong enough that the icon is easy to find (and right-click) even when CPU and memory are low.
            Arc(7.4f * s, 1, 0.5);
            Arc(3.9f * s, 1, 0.5);
            Arc(7.4f * s, cpu, 1);
            Arc(3.9f * s, memory, 1);
            if (level != Level.Ok) Draw.Dot(g, c, 3.2f * s, Palette.For(level));
        }
        return ToIcon(bmp);
    }

    /// <summary>The app icon: the floating gauge on a dark disc (also used for the .ico and About box).</summary>
    public static Bitmap AppImage(int size, double cpu = 0.62, double memory = 0.78, Level level = Level.Ok)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        Draw.HighQuality(g);
        g.Clear(Color.Transparent);
        FloatingGauge.DrawOrb(g, new RectangleF(0, 0, size, size), cpu, memory, level, shadow: false);
        return bmp;
    }

    private static Icon ToIcon(Bitmap bmp)
    {
        IntPtr handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();   // the clone owns its own handle, so the GDI handle can be freed now
        }
        finally
        {
            Native.DestroyIcon(handle);
        }
    }
}
