using Avalonia;

namespace Rosa.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("--self-test", StringComparison.OrdinalIgnoreCase))
        {
            return SelfTest.Run(args);
        }

        // 0.16.3: Settings > Storage deletes what ROSA had open after it has closed
        if (args.Length > 1 && args[0].Equals("--delete-storage", StringComparison.OrdinalIgnoreCase))
        {
            return Services.Storage.RunPlanFile(args[1]);
        }

        if (args.Length > 0 && args[0].Equals("--evaluate", StringComparison.OrdinalIgnoreCase))
        {
            return Evaluate.Run(args);
        }

        if (args.Length > 0 && args[0].Equals("--evaluate-library", StringComparison.OrdinalIgnoreCase))
        {
            return EvaluateLibrary.Run(args);
        }

        // First start after Photo Location Identifier 0.9.x: move the library to the ROSA folder
        LibraryUpgrade.Run();

        // plant lists of earlier versions: each version unpacks its own (about 160 MB each)
        Services.Storage.CleanOldPlantLists(AppPaths.DataFolder);

        // The library chosen in Settings (Open another library)
        AppPaths.ChosenLibrary = AppSettings.Load().LibraryPath;

        // One window per library: a second start passes its files to the first one and ends
        var paths = args.Where(a => File.Exists(a) || Directory.Exists(a)).ToList();
        if (Environment.GetEnvironmentVariable("ROSA_MULTI") != "1")
        {
            App.Instance = Services.SingleInstance.TryStart(Services.SingleInstance.KeyFor(AppPaths.DatabasePath), paths);
            if (App.Instance == null)
            {
                return 0;
            }
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
