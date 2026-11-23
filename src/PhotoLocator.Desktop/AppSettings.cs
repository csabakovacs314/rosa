using System.Text.Json;

namespace PhotoLocator.Desktop;

/// <summary>Things the app remembers between runs (rule E4): window, view, library filter, export folder.</summary>
public sealed class AppSettings
{
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool Maximized { get; set; }
    public bool MapView { get; set; }
    public string? Filter { get; set; }
    public string? LastExportFolder { get; set; }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string DefaultPath => Path.Combine(AppPaths.DataFolder, "settings.json");

    public static AppSettings Load(string? path = null)
    {
        try
        {
            var p = path ?? DefaultPath;
            return File.Exists(p) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(p)) ?? new AppSettings() : new AppSettings();
        }
        catch (Exception)
        {
            return new AppSettings(); // a broken settings file never stops the app
        }
    }

    public void Save(string? path = null)
    {
        try
        {
            var p = path ?? DefaultPath;
            var tmp = p + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
            File.Move(tmp, p, overwrite: true);
        }
        catch (Exception)
        {
            // settings are a convenience only
        }
    }
}
