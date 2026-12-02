using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace PCVitals;

/// <summary>The Mac Vitals palette, converted from Theme.swift.</summary>
public static class Palette
{
    public static readonly Color Cpu = Color.FromArgb(168, 171, 255);      // soft indigo
    public static readonly Color Memory = Color.FromArgb(79, 224, 201);    // teal
    public static readonly Color Modified = Color.FromArgb(232, 161, 77);
    public static readonly Color Standby = Color.FromArgb(140, 140, 150);
    public static readonly Color Ok = Color.FromArgb(77, 194, 122);
    public static readonly Color Warm = Color.FromArgb(79, 168, 255);      // blue, as chosen for "warm"
    public static readonly Color Hot = Color.FromArgb(255, 117, 117);

    public static Color For(Level level) => level switch { Level.Hot => Hot, Level.Warm => Warm, _ => Ok };

    /// <summary>Darker versions for a light taskbar or light panel, so thin strokes stay readable.</summary>
    public static Color OnLight(Color c) => Color.FromArgb(c.A, (int)(c.R * 0.62), (int)(c.G * 0.62), (int)(c.B * 0.62));
}

/// <summary>Panel colours for the current Windows app theme.</summary>
public sealed record UiTheme(bool Dark, Color Background, Color Card, Color Text, Color Secondary, Color Tertiary, Color Track, Color Border)
{
    public static readonly UiTheme DarkTheme = new(true,
        Color.FromArgb(32, 32, 34), Color.FromArgb(44, 44, 47), Color.FromArgb(240, 240, 242),
        Color.FromArgb(160, 160, 168), Color.FromArgb(112, 112, 120), Color.FromArgb(60, 60, 66), Color.FromArgb(70, 70, 76));

    public static readonly UiTheme LightTheme = new(false,
        Color.FromArgb(243, 243, 245), Color.FromArgb(255, 255, 255), Color.FromArgb(26, 26, 28),
        Color.FromArgb(96, 96, 104), Color.FromArgb(140, 140, 148), Color.FromArgb(226, 226, 232), Color.FromArgb(214, 214, 220));

    public static UiTheme Current => SystemTheme.AppsUseLight ? LightTheme : DarkTheme;

    public Color Accent(Color c) => Dark ? c : Palette.OnLight(c);
}

/// <summary>Reads Windows' light/dark settings. Taskbar and apps can differ ("Custom" colour mode).</summary>
public static class SystemTheme
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool TaskbarUsesLight => Read("SystemUsesLightTheme", false);
    public static bool AppsUseLight => Read("AppsUseLightTheme", false);

    private static bool Read(string name, bool fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue(name) is int value ? value != 0 : fallback;
        }
        catch { return fallback; }
    }
}

public static class Draw
{
    /// <summary>A 270° ring that fills clockwise from the lower left, like a speedometer.</summary>
    public static void Ring(Graphics g, RectangleF bounds, double fraction, Color color, float lineWidth, Color track)
    {
        var rect = RectangleF.Inflate(bounds, -lineWidth / 2, -lineWidth / 2);
        using (var trackPen = RoundPen(track, lineWidth)) g.DrawArc(trackPen, rect, 135, 270);
        float sweep = 270f * (float)Math.Clamp(fraction, 0, 1);
        if (sweep < 0.5f) return;
        using var pen = RoundPen(color, lineWidth);
        g.DrawArc(pen, rect, 135, sweep);
    }

    public static Pen RoundPen(Color color, float width) =>
        new(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, RectangleF r, float radius, Color color)
    {
        using var path = RoundedRect(r, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void Dot(Graphics g, PointF center, float diameter, Color color)
    {
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, center.X - diameter / 2, center.Y - diameter / 2, diameter, diameter);
    }

    public static void HighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.CompositingQuality = CompositingQuality.HighQuality;
    }

    public static Color Alpha(Color c, double alpha) => Color.FromArgb((int)Math.Round(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);
}
