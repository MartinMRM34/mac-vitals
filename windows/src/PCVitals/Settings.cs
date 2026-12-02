using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCVitals;

public enum Corner { TopRight, TopLeft, BottomRight, BottomLeft }

public static class CornerInfo
{
    public static string Title(this Corner corner) => corner switch
    {
        Corner.TopRight => "Top Right",
        Corner.TopLeft => "Top Left",
        Corner.BottomRight => "Bottom Right",
        _ => "Bottom Left",
    };
}

/// <summary>How the floating gauge looks: the round orb, or a pill like the Mac menu bar item (rings plus numbers).</summary>
public enum GaugeStyle { Circles, Pill }

public static class GaugeStyleInfo
{
    public static string Title(this GaugeStyle style) => style switch
    {
        GaugeStyle.Pill => "Pill with Numbers",
        _ => "Circles",
    };
}

/// <summary>
/// Preferences, saved as JSON in %APPDATA%\PC Vitals\settings.json. A copy running as administrator reads them
/// but never writes: changes made there last until it quits (see <see cref="Elevation"/>).
/// </summary>
public sealed class Settings
{
    public bool ShowGauge { get; set; } = true;
    public Corner Corner { get; set; } = Corner.TopRight;
    public GaugeStyle GaugeStyle { get; set; } = GaugeStyle.Circles;
    public bool NumberCpu { get; set; }
    public bool NumberMemory { get; set; }
    public bool NumberTemperature { get; set; }
    /// <summary>Temperatures are an optional extra: off until the user turns them on.</summary>
    public TempSource TempSource { get; set; } = TempSource.Off;
    public bool SortByMemory { get; set; }

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PC Vitals");

    private static string FilePath => Path.Combine(Folder, "settings.json");
    // Enums only as their names: no numbers, so a hand-edited file can't smuggle in an undefined value.
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options) is { } loaded)
            {
                var defaults = new Settings();
                if (!Enum.IsDefined(loaded.Corner)) loaded.Corner = defaults.Corner;
                if (!Enum.IsDefined(loaded.GaugeStyle)) loaded.GaugeStyle = defaults.GaugeStyle;
                if (!Enum.IsDefined(loaded.TempSource)) loaded.TempSource = defaults.TempSource;
                return loaded;
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Settings unreadable, using defaults", ex);
        }
        return new Settings();
    }

    public void Save()
    {
        if (Elevation.IsElevated) return;   // never write files as administrator; this session keeps the change
        try
        {
            Directory.CreateDirectory(Folder);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            ErrorLog.Write("Settings not saved", ex);
        }
    }
}

/// <summary>
/// Appends unexpected errors to %APPDATA%\PC Vitals\error.log (kept under 256 KB). Does nothing when running as
/// administrator, so an elevated copy never writes into a folder the normal user controls.
/// </summary>
public static class ErrorLog
{
    private static readonly object Gate = new();
    public static string FilePath => Path.Combine(Settings.Folder, "error.log");

    public static void Write(string context, Exception ex)
    {
        if (Elevation.IsElevated) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Settings.Folder);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 256 * 1024) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {context}: {ex}\r\n\r\n");
            }
        }
        catch { }
    }
}

/// <summary>Whether this copy runs as administrator (Restart as Administrator). Checked once at start.</summary>
public static class Elevation
{
    public static bool IsElevated { get; } = Check();

    private static bool Check()
    {
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }
}
