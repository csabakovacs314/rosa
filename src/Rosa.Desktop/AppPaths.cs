namespace Rosa.Desktop;

/// <summary>
/// Where the library and the map tile cache live.
/// Normal mode: %LOCALAPPDATA%\ROSA (before 0.10.0: %LOCALAPPDATA%\PhotoLocator, see <see cref="LibraryUpgrade"/>).
/// Portable mode (a file named "portable.txt" next to Rosa.exe): a "data" folder next to the exe.
/// </summary>
public static class AppPaths
{
    public const string FolderName = "ROSA";

    /// <summary>The data folder of the versions before 0.10.0, when the app was called Photo Location Identifier.</summary>
    public const string LegacyFolderName = "PhotoLocator";

    public static bool IsPortable =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));

    /// <summary>Set by tests to keep their data away from the real one.</summary>
    public static string? LocalAppDataOverride { get; set; }

    public static string LocalAppData =>
        LocalAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string LegacyDataFolder => Path.Combine(LocalAppData, LegacyFolderName);

    /// <summary>Set when the 0.9.x folder could not be moved yet (the old app was open): this run keeps using it.</summary>
    public static string? DataFolderOverride { get; set; }

    public static string DataFolder
    {
        get
        {
            var dir = DataFolderOverride ?? (IsPortable
                ? Path.Combine(AppContext.BaseDirectory, "data")
                : Path.Combine(LocalAppData, FolderName));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>The library chosen in Settings (Open another library), or null for the default one.</summary>
    public static string? ChosenLibrary { get; set; }

    public static string DefaultDatabasePath => Path.Combine(DataFolder, "library.db");

    /// <summary>ROSA_DB (or the older PHOTOLOCATOR_DB) points to another library file, for tests and support.</summary>
    public static string DatabasePath =>
        (Environment.GetEnvironmentVariable("ROSA_DB") ?? Environment.GetEnvironmentVariable("PHOTOLOCATOR_DB")) is { Length: > 0 } custom
            ? custom
            : ChosenLibrary is { Length: > 0 } chosen && Directory.Exists(Path.GetDirectoryName(chosen))
                ? chosen
                : DefaultDatabasePath;

    public static string TileCacheFolder
    {
        get
        {
            var dir = Path.Combine(DataFolder, "tiles");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string Version =>
        typeof(AppPaths).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";
}
