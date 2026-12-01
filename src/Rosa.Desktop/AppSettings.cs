using System.Text.Json;

namespace Rosa.Desktop;

/// <summary>Things the app remembers between runs (rule E4): window, view, filters, folders, theme, map layer.</summary>
public sealed class AppSettings
{
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }

    /// <summary>0.16.1: where the Identify window was, and its size (null: about 90 % of the screen, centred).</summary>
    public double? IdentifyX { get; set; }

    public double? IdentifyY { get; set; }
    public double? IdentifyWidth { get; set; }
    public double? IdentifyHeight { get; set; }
    public bool IdentifyMaximized { get; set; }
    public bool Maximized { get; set; }
    public bool MapView { get; set; }
    public string? Filter { get; set; }
    public string? LastExportFolder { get; set; }

    // 0.5.0
    public bool GridView { get; set; }

    /// <summary>"System", "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";

    public bool HideScreenshots { get; set; }

    /// <summary>"Street", "Terrain" or "Satellite".</summary>
    public string MapLayer { get; set; } = "Street";

    public bool ShowRoute { get; set; }
    public List<string> WatchedFolders { get; set; } = new();
    public bool TourDone { get; set; }
    public string? LastCopyFolder { get; set; }

    // 0.8
    public bool StackSimilar { get; set; }
    public List<FavouritePlace> FavouritePlaces { get; set; } = new();
    public List<string> HiddenColumns { get; set; } = new() { "Rating", "Tags", "Source", "Size", "Folder" };
    public Dictionary<string, double> ColumnWidths { get; set; } = new();
    public string GroupBy { get; set; } = "None";

    /// <summary>Read text in pictures (Windows OCR, on this PC).</summary>
    public bool ReadText { get; set; } = true;

    /// <summary>Analyse pictures with the AI pack when it is installed (content search, location hints).</summary>
    public bool AnalysePictures { get; set; } = true;

    /// <summary>Another library than the default one (null: the default library in the data folder).</summary>
    public string? LibraryPath { get; set; }
    public List<string> RecentLibraries { get; set; } = new();

    /// <summary>Maps for papers: "Off" (the simple photo checker), "Studio", "Wizard" or "Study".</summary>
    public string FigureLayout { get; set; } = "Studio";

    public long? FigureStudyId { get; set; }

    /// <summary>Width in km of the map in the photo details.</summary>
    public double DetailsMapKm { get; set; } = 2;

    // 0.10.0: free for research and non-profit use (honour system, nothing is sent anywhere)
    public bool ResearchUseConfirmed { get; set; }

    /// <summary>The user's own MapTiler key: the street map then comes from MapTiler instead of OpenStreetMap's servers.</summary>
    public string? MapTilerKey { get; set; }

    /// <summary>The user's own Pl@ntNet API key for plant recognition (free plan: 500 identifications a day).</summary>
    public string? PlantNetKey { get; set; }

    /// <summary>0.13.0: open on Home (the five steps) instead of the library.</summary>
    public bool StartOnHome { get; set; } = DefaultStartOnHome;

    /// <summary>Tests of the library start in the library, as before 0.13.0.</summary>
    public static bool DefaultStartOnHome { get; set; } = true;

    // 0.12.0: plant recognition
    /// <summary>True once the user agreed to send copies of pictures to Pl@ntNet (asked before the first upload).</summary>
    public bool PlantNetConsented { get; set; }

    /// <summary>Pl@ntNet flora to identify against ("all" = worldwide).</summary>
    public string PlantNetFlora { get; set; } = "all";

    public string? PlantNetFloraTitle { get; set; }

    /// <summary>Last "remaining today" Pl@ntNet reported, and the UTC day it belongs to.</summary>
    public int? PlantNetRemaining { get; set; }

    public string? PlantNetRemainingDay { get; set; }

    /// <summary>The one-off 0.12.0 pass that copies plant-name tags into the new species field has run.</summary>
    public bool SpeciesFromTagsDone { get; set; }

    // 0.15.0: field days
    /// <summary>Where field day copies are kept; null means "Field days" next to the library.</summary>
    public string? FieldDaysFolder { get; set; }

    /// <summary>Folders field photos came from, most recent first (offered first next time).</summary>
    public List<RecentFieldSource> FieldSources { get; set; } = new();

    /// <summary>The recorder last typed for a field day.</summary>
    public string? FieldRecorder { get; set; }

    /// <summary>Open the last field day straight away instead of asking where the photos are.</summary>
    public bool FieldOpenLast { get; set; }

    public long? LastFieldDayId { get; set; }

    // 0.16.0: languages
    /// <summary>"en" or "es"; null: the language chosen in the installer, else the language of Windows.</summary>
    public string? Language { get; set; }

    /// <summary>Language of figures, captions, tables and reports: "en", "es", or null for the interface language.</summary>
    public string? ExportLanguage { get; set; }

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

/// <summary>0.15.0: a folder field photos came from.</summary>
public sealed class RecentFieldSource
{
    public string Label { get; set; } = "";
    public string Path { get; set; } = "";
    public string Kind { get; set; } = "Folder";
    public DateTime UsedUtc { get; set; }
}

public sealed class FavouritePlace
{
    public string Name { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double Resolution { get; set; } = 10;
}
