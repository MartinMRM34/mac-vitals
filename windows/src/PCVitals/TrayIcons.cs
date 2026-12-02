using System.Drawing.Drawing2D;

namespace PCVitals;

/// <summary>Draws PC Vitals' one notification-area icon: the two-ring gauge, or the chosen numbers in its place.</summary>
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

    /// <summary>One value drawn inside the tray icon: its text ("12", "9.9", "45") and the colour that says what it is.</summary>
    public readonly record struct Reading(string Text, Color Accent);

    /// <summary>
    /// The tray icon with numbers in it, replacing the gauge. One reading is a big number with a coloured bar
    /// underneath; two or three are stacked rows, each with a small coloured mark on the left. Digits are drawn
    /// as outlines scaled to a whole number of pixels tall and placed on pixel edges, so they stay crisp at 16, 20,
    /// 24 and 32 px; rows only 5 px tall (three rows at 16 px) use a 3 × 5 pixel font instead.
    /// </summary>
    public static Icon Numbers(IReadOnlyList<Reading> readings, bool lightTaskbar, int size = 0)
    {
        if (size <= 0) size = IconSize;
        using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Draw.HighQuality(g);   // HighQuality pixel offset: whole-number coordinates are pixel edges
            g.Clear(Color.Transparent);
            var ink = lightTaskbar ? Color.Black : Color.White;
            Color Mark(Color c) => lightTaskbar ? Palette.OnLight(c) : c;
            if (readings.Count == 1) DrawOne(g, size, readings[0].Text, ink, Mark(readings[0].Accent));
            else if (readings.Count > 1) DrawRows(g, size, readings, ink, Mark);
        }
        return ToIcon(bmp);
    }

    private static void DrawOne(Graphics g, int size, string text, Color ink, Color accent)
    {
        int bar = Math.Max(2, (int)MathF.Round(size / 8f));
        int area = size - bar - 1;                      // room above the bar, with a 1 px gap
        int h = FitHeight(text, size, area);
        FillText(g, text, h, size / 2f, centre: true, top: (area - h + 1) / 2, ink);
        Draw.FillRounded(g, new RectangleF(MathF.Round(size * 0.15f), size - bar, size - 2 * MathF.Round(size * 0.15f), bar),
            bar / 2f, accent);
    }

    private static void DrawRows(Graphics g, int size, IReadOnlyList<Reading> readings, Color ink, Func<Color, Color> mark)
    {
        int n = readings.Count;
        int markWidth = Math.Max(2, (int)MathF.Round(size / 10f));
        int markGap = Math.Max(1, size / 16);
        int textWidth = size - markWidth - markGap;

        // Rows of whole pixels, 1 px apart when there's room; at 16 px three rows touch rather than shrink to 4 px.
        int h = (size - (n - 1)) / n;
        if (h < 5) h = size / n;
        foreach (var r in readings) h = Math.Min(h, FitHeight(r.Text, textWidth, h));   // one height for every row
        int gap = n > 1 ? Math.Min((size - n * h) / (n - 1), Math.Max(1, h / 3)) : 0;
        int top = (size - (n * h + (n - 1) * gap)) / 2;

        // 5 px is too small for anti-aliased outlines; a pixel font stays sharp there (three rows at 100 % scaling).
        bool pixels = h == PixelRows && readings.All(r => PixelWidth(r.Text) is > 0 and var w && w <= textWidth);

        foreach (var r in readings)
        {
            Draw.FillRounded(g, new RectangleF(0, top, markWidth, h), markWidth / 2f, mark(r.Accent));
            // Right-aligned, so the digits line up.
            if (pixels) FillPixelText(g, r.Text, size - PixelWidth(r.Text), top, ink);
            else FillText(g, r.Text, h, size, centre: false, top, ink);
            top += h + gap;
        }
    }

    // ---------- 3 × 5 pixel digits, for the smallest rows ----------

    private const int PixelRows = 5;

    private static readonly Dictionary<char, string[]> PixelGlyphs = new()
    {
        ['0'] = ["###", "#.#", "#.#", "#.#", "###"],
        ['1'] = [".#.", "##.", ".#.", ".#.", "###"],
        ['2'] = ["###", "..#", "###", "#..", "###"],
        ['3'] = ["###", "..#", "###", "..#", "###"],
        ['4'] = ["#.#", "#.#", "###", "..#", "..#"],
        ['5'] = ["###", "#..", "###", "..#", "###"],
        ['6'] = ["###", "#..", "###", "#.#", "###"],
        ['7'] = ["###", "..#", "..#", "..#", "..#"],
        ['8'] = ["###", "#.#", "###", "#.#", "###"],
        ['9'] = ["###", "#.#", "###", "..#", "###"],
        ['.'] = [".", ".", ".", ".", "#"],
        ['–'] = ["...", "...", "###", "...", "..."],
    };

    /// <summary>Width in pixels of the text in the pixel font (1 px between glyphs), or 0 if a character isn't in it.</summary>
    private static int PixelWidth(string text)
    {
        int width = 0;
        foreach (char ch in text)
        {
            if (!PixelGlyphs.TryGetValue(ch, out var glyph)) return 0;
            width += glyph[0].Length + (width > 0 ? 1 : 0);
        }
        return width;
    }

    private static void FillPixelText(Graphics g, string text, int left, int top, Color ink)
    {
        using var brush = new SolidBrush(ink);
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        foreach (char ch in text)
        {
            var glyph = PixelGlyphs[ch];
            for (int y = 0; y < glyph.Length; y++)
                for (int x = 0; x < glyph[y].Length; x++)
                    if (glyph[y][x] == '#') g.FillRectangle(brush, left + x, top + y, 1, 1);
            left += glyph[0].Length + 1;
        }
        g.SmoothingMode = mode;
    }

    // ---------- digits as outlines ----------

    private static readonly FontFamily Face = new("Segoe UI");
    private const float Em = 100f;   // outlines are built at this size, then scaled to fit

    private static GraphicsPath Outline(string text)
    {
        var path = new GraphicsPath();
        path.AddString(text, Face, (int)FontStyle.Bold, Em, PointF.Empty, StringFormat.GenericTypographic);
        return path;
    }

    /// <summary>
    /// The digits' flat top and baseline (from "147") at <see cref="Em"/>. Every number is scaled and placed by this
    /// box, not by its own outline, so "10" and "88" are the same height and their flat edges land on pixel edges.
    /// </summary>
    private static readonly RectangleF DigitBox = Bounds("147");

    // Outline widths at Em, by the text's shape (each digit as 0), so a number keeps its size as its digits change.
    private static readonly Dictionary<string, float> ShapeWidths = new();

    private static RectangleF Bounds(string text)
    {
        using var path = Outline(text);
        return path.GetBounds();
    }

    /// <summary>Tallest whole-pixel digit height, up to <paramref name="max"/>, at which the text fits the width. UI thread only.</summary>
    private static int FitHeight(string text, float width, int max)
    {
        string shape = new(text.Select(ch => char.IsAsciiDigit(ch) ? '0' : ch).ToArray());
        if (!ShapeWidths.TryGetValue(shape, out float w))
        {
            if (ShapeWidths.Count > 64) ShapeWidths.Clear();
            ShapeWidths[shape] = w = Bounds(shape).Width;
        }
        int h = max;
        while (h > 3 && w * h / DigitBox.Height > width) h--;
        return h;
    }

    /// <summary>Fills the text with its digits <paramref name="h"/> px tall from <paramref name="top"/>, centred on x or ending at x.</summary>
    private static void FillText(Graphics g, string text, int h, float x, bool centre, int top, Color ink)
    {
        using var path = Outline(text);
        var ink0 = path.GetBounds();
        if (ink0.Width <= 0) return;
        float scale = h / DigitBox.Height;
        float width = ink0.Width * scale;
        float left = MathF.Round(centre ? x - width / 2 : x - width);
        using (var m = new Matrix())
        {
            m.Translate(left, top);
            m.Scale(scale, scale);
            m.Translate(-ink0.X, -DigitBox.Y);
            path.Transform(m);
        }
        using var brush = new SolidBrush(ink);
        g.FillPath(brush, path);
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
