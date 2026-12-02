using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PCVitals;

/// <summary>Draws the notification-area icons: the two-ring gauge and the optional number icons.</summary>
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
            Arc(7.4f * s, 1, 0.3);
            Arc(3.9f * s, 1, 0.3);
            Arc(7.4f * s, cpu, 1);
            Arc(3.9f * s, memory, 1);
            if (level != Level.Ok) Draw.Dot(g, c, 3.2f * s, Palette.For(level));
        }
        return ToIcon(bmp);
    }

    /// <summary>A number icon such as "12", "28" or "52", with a coloured bar underneath saying what it is.</summary>
    public static Icon Number(string text, Color accent, bool lightTaskbar)
    {
        int size = IconSize;
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;   // ClearType can't draw on a transparent icon
            var ink = lightTaskbar ? Color.Black : Color.White;
            float barHeight = Math.Max(2, size / 8f);
            var box = new RectangleF(0, 0, size, size - barHeight - 1);

            float px = FitFontSize(g, text, size, box.Height);
            using (var font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(ink))
            {
                var measured = g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic);
                float x = (size - measured.Width) / 2f;
                float y = (box.Height - measured.Height) / 2f + 0.5f;
                g.DrawString(text, font, brush, x, y, StringFormat.GenericTypographic);
            }
            Draw.FillRounded(g, new RectangleF(size * 0.15f, size - barHeight, size * 0.7f, barHeight), barHeight / 2,
                lightTaskbar ? Palette.OnLight(accent) : accent);
        }
        return ToIcon(bmp);
    }

    // Font sizes already fitted, by icon size and the text's shape. Segoe UI digits share one width, so "12" and
    // "87" fit the same size; the shape (each digit as 0) keeps "9.9" apart from "128".
    private static readonly Dictionary<(int Size, string Shape), float> FitCache = new();

    /// <summary>Largest bold font size (px) whose text fits the icon width. UI thread only.</summary>
    private static float FitFontSize(Graphics g, string text, int size, float height)
    {
        var key = (size, new string(text.Select(ch => char.IsAsciiDigit(ch) ? '0' : ch).ToArray()));
        if (FitCache.TryGetValue(key, out float cached)) return cached;

        float px = height * 1.05f;
        for (int tries = 0; tries < 40 && px >= 6; tries++)
        {
            using var font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            if (g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width <= size + 0.5f) break;
            px -= 0.5f;
        }
        px = Math.Max(px, 6);
        if (FitCache.Count > 64) FitCache.Clear();
        FitCache[key] = px;
        return px;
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
