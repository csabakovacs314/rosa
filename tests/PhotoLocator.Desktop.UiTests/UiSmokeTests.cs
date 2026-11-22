using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImageMagick;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop;
using PhotoLocator.Desktop.Services;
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

internal static class Ui
{
    public const int PhotoCount = 14;

    public static string Samples => Path.Combine(AppContext.BaseDirectory, "samples");

    public static string Temp(string ext) =>
        Path.Combine(Path.GetTempPath(), "photolocator-ui", Guid.NewGuid().ToString("N") + ext);

    public static string OutDir
    {
        get
        {
            var d = Environment.GetEnvironmentVariable("PHOTOLOCATOR_SHOTS") ?? Path.Combine(Path.GetTempPath(), "photolocator-shots");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static void Pump(int times = 5)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Pumps the UI thread until the condition holds (background work posts back to it).</summary>
    public static bool WaitFor(Func<bool> condition, int timeoutMs = 15000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            Pump(2);
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return condition();
    }

    public static void Shot(MainWindow w, string name)
    {
        Pump(10);
        using var frame = w.CaptureRenderedFrame();
        frame?.Save(Path.Combine(OutDir, name));
    }
}

public class RendererTests
{
    private static (uint W, uint H) SizeOf(string path)
    {
        var info = new MagickImageInfo(path);
        Assert.Equal(MagickFormat.Jpeg, info.Format);
        return (info.Width, info.Height);
    }

    [Fact]
    public void Exif_rotation_is_applied()
    {
        var dest = Ui.Temp(".jpg");
        Assert.Null(ThumbnailRenderer.Render(Path.Combine(Ui.Samples, "rotated_portrait.jpg"), dest, 160));
        Assert.Equal((120u, 160u), SizeOf(dest)); // stored 1600 x 1200 landscape, shown as portrait
    }

    [Theory]
    [InlineData("phone_dublin.jpg")]
    [InlineData("phone_dublin_2.heic")]
    [InlineData("trip/nested_kinsale.webp")]
    [InlineData("screenshot.png")]
    public void Supported_formats_render(string file)
    {
        var dest = Ui.Temp(".jpg");
        Assert.Null(ThumbnailRenderer.Render(Path.Combine(Ui.Samples, file), dest, 160));
        var (w, h) = SizeOf(dest);
        Assert.Equal(160u, Math.Max(w, h));
    }

    [Fact]
    public void Broken_and_unsupported_files_return_an_error_without_throwing()
    {
        var broken = Ui.Temp(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
        File.WriteAllText(broken, "not really a jpeg");
        Assert.NotNull(ThumbnailRenderer.Render(broken, Ui.Temp(".jpg"), 160));
        Assert.NotNull(ThumbnailRenderer.Render(Path.Combine(Ui.Samples, "readme_not_a_photo.txt"), Ui.Temp(".jpg"), 160));
    }

    [Fact]
    public void Content_type_is_never_guessed()
    {
        // A PNG renamed to .jpg is read with the JPEG decoder only, so it fails instead of being sniffed.
        var fake = Ui.Temp(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        File.Copy(Path.Combine(Ui.Samples, "screenshot.png"), fake);
        Assert.NotNull(ThumbnailRenderer.Render(fake, Ui.Temp(".jpg"), 160));
    }
}

public class UiSmokeTests
{
    private static (MainWindow, MainViewModel) Open(PhotoRepository repo)
    {
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        return (w, vm);
    }

    [AvaloniaFact]
    public void Empty_library_shows_first_run()
    {
        var (w, vm) = Open(new PhotoRepository(Ui.Temp(".db")));
        Assert.True(vm.ShowEmptyState);
        Ui.Shot(w, "01-empty.png");
    }

    [AvaloniaFact]
    public async Task Library_list_details_previews_and_map_render()
    {
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo).ImportAsync(new[] { Ui.Samples });
        var (w, vm) = Open(repo);
        Assert.Equal(Ui.PhotoCount, vm.Photos.Count);

        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "edited_photoshop_vienna.jpg");
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.Preview != null), "preview did not load");
        Assert.True(Ui.WaitFor(() => vm.Photos.Take(8).All(p => p.Thumbnail != null)), "thumbnails did not load");
        Ui.Shot(w, "02-list-edited.png");

        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "rotated_portrait.jpg");
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.Preview != null));
        var preview = vm.SelectedPhoto!.Preview!;
        Assert.True(preview.PixelSize.Height > preview.PixelSize.Width, "preview must be portrait");
        Ui.Shot(w, "03-rotated.png");

        vm.SelectedNav = vm.NavItems[3];
        Assert.All(vm.Photos, p => Assert.True(p.Record.NeedsAttention));
        Ui.Shot(w, "04-needs-attention.png");

        vm.SelectedNav = vm.NavItems[0];
        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "phone_dublin.jpg");
        vm.ShowMapCommand.Execute(null);
        Assert.True(vm.IsMapView);
        Ui.Pump(20);
        w.Map!.ZoomToAll();
        Assert.True(Ui.WaitFor(() => w.Map!.PinCount > 0));
        var located = vm.Photos.Count(p => p.HasLocation);
        Assert.InRange(w.Map!.PinCount, 1, located - 1); // at least the Dublin photos are grouped
        Ui.Shot(w, "05-map-clusters.png");

        vm.SearchText = "snapseed";
        Assert.Single(vm.Photos);
        vm.ShowListCommand.Execute(null);
        Ui.Shot(w, "06-search.png");
    }

    [AvaloniaFact]
    public void Missing_file_gives_a_reason_instead_of_a_preview()
    {
        var svc = new ThumbnailService(Ui.Temp("-thumbs"));
        var bmp = svc.GetAsync(new string('a', 64), Ui.Temp(".jpg"), 160).GetAwaiter().GetResult();
        Assert.Null(bmp);
        Assert.True(svc.HasFailed(new string('a', 64), 160));
        Assert.Contains("no longer there", svc.FailureReason(new string('a', 64), 160));
    }

    [AvaloniaFact]
    public void Same_preview_is_served_from_memory()
    {
        var svc = new ThumbnailService(Ui.Temp("-thumbs"));
        var src = Path.Combine(Ui.Samples, "phone_dublin.jpg");
        var sha = new string('b', 64);
        var a = svc.GetAsync(sha, src, 160).GetAwaiter().GetResult();
        var b = svc.GetAsync(sha, src, 160).GetAwaiter().GetResult();
        Assert.NotNull(a);
        Assert.Same(a, b);
        Assert.True(File.Exists(svc.CachePath(sha, 160)));
    }
}
