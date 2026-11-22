using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop;
using PhotoLocator.Desktop.ViewModels;
using PhotoLocator.Desktop.Views;

[assembly: AvaloniaTestApplication(typeof(PhotoLocator.Desktop.UiTests.TestApp))]

namespace PhotoLocator.Desktop.UiTests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public class UiSmokeTests
{
    private static string OutDir
    {
        get
        {
            var d = Environment.GetEnvironmentVariable("PHOTOLOCATOR_SHOTS") ?? Path.Combine(Path.GetTempPath(), "photolocator-shots");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    private static void Pump(int times = 5)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Shot(MainWindow w, string name)
    {
        Pump(10);
        using var frame = w.CaptureRenderedFrame();
        frame?.Save(Path.Combine(OutDir, name));
    }

    [AvaloniaFact]
    public void Empty_library_shows_first_run()
    {
        var repo = new PhotoRepository(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db"));
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        Assert.True(vm.ShowEmptyState);
        Shot(w, "01-empty.png");
    }

    [AvaloniaFact]
    public async Task Library_list_details_and_map_render()
    {
        var repo = new PhotoRepository(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db"));
        await new ImportService(repo).ImportAsync(new[] { Path.Combine(AppContext.BaseDirectory, "samples") });
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        Assert.Equal(12, vm.Photos.Count);
        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "edited_photoshop_vienna.jpg");
        Shot(w, "02-list-edited.png");

        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "phone_dublin.jpg");
        Shot(w, "03-list-dublin.png");

        vm.SelectedNav = vm.NavItems[3];
        Assert.All(vm.Photos, p => Assert.True(p.Record.NeedsAttention));
        Shot(w, "04-needs-attention.png");

        vm.SelectedNav = vm.NavItems[0];
        vm.ShowMapCommand.Execute(null);
        Assert.True(vm.IsMapView);
        Shot(w, "05-map.png");

        vm.SearchText = "snapseed";
        Assert.Single(vm.Photos);
        vm.ShowListCommand.Execute(null);
        Shot(w, "06-search.png");
    }
}
