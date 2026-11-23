namespace PhotoLocator.Desktop;

/// <summary>
/// Where the library and the map tile cache live.
/// Normal mode: %LOCALAPPDATA%\PhotoLocator. Portable mode (a file named "portable.txt"
/// next to PhotoLocator.exe): a "data" folder next to the exe.
/// </summary>
public static class AppPaths
{
    public static bool IsPortable =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));

    public static string DataFolder
    {
        get
        {
            var dir = IsPortable
                ? Path.Combine(AppContext.BaseDirectory, "data")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoLocator");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>The library chosen in Settings (Open another library), or null for the default one.</summary>
    public static string? ChosenLibrary { get; set; }

    public static string DefaultDatabasePath => Path.Combine(DataFolder, "library.db");

    public static string DatabasePath =>
        Environment.GetEnvironmentVariable("PHOTOLOCATOR_DB") is { Length: > 0 } custom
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
