using Rosa.Core.Import;
using Rosa.Core.Storage;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.UiTests;

/// <summary>0.10.0: the rename to ROSA (library move from the 0.9.x folder).</summary>
public class Features0100Tests
{
    [Fact]
    public async Task Library_moves_from_the_PhotoLocator_folder_and_is_checked()
    {
        var local = Ui.Temp("-localappdata");
        var oldDir = Path.Combine(local, "PhotoLocator");
        Directory.CreateDirectory(oldDir);
        var oldDb = Path.Combine(oldDir, "library.db");
        var repo = new PhotoRepository(oldDb);
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        var photos = repo.GetAll().Count;
        Assert.True(photos > 0);

        Directory.CreateDirectory(Path.Combine(oldDir, "thumbs", "ab"));
        File.WriteAllText(Path.Combine(oldDir, "thumbs", "ab", "x.jpg"), "thumb");
        Directory.CreateDirectory(Path.Combine(oldDir, "studies"));
        File.WriteAllText(Path.Combine(oldDir, "studies", "keep.txt"), "kept");
        new AppSettings { LibraryPath = oldDb, RecentLibraries = { oldDb, "D:\\elsewhere\\other.db" }, Theme = "Dark" }
            .Save(Path.Combine(oldDir, "settings.json"));

        var outcome = LibraryUpgrade.RunIn(local);

        Assert.NotNull(outcome);
        Assert.False(outcome!.Warning, outcome.Detail);
        Assert.Contains(photos.ToString(System.Globalization.CultureInfo.InvariantCulture) + " photos", outcome.Detail);
        var newDir = Path.Combine(local, "ROSA");
        Assert.Equal(photos, LibraryUpgrade.CountAndCheckpoint(Path.Combine(newDir, "library.db"), checkIntegrity: true));
        Assert.True(File.Exists(oldDb), "the old library stays as a backup");
        Assert.True(File.Exists(Path.Combine(oldDir, "MOVED TO ROSA.txt")));
        Assert.True(File.Exists(Path.Combine(newDir, "studies", "keep.txt")), "other folders are copied");
        Assert.True(File.Exists(Path.Combine(newDir, "thumbs", "ab", "x.jpg")), "caches are moved");
        Assert.False(Directory.Exists(Path.Combine(oldDir, "thumbs")));

        var settings = AppSettings.Load(Path.Combine(newDir, "settings.json"));
        Assert.Equal(Path.Combine(newDir, "library.db"), settings.LibraryPath);
        Assert.Contains("D:\\elsewhere\\other.db", settings.RecentLibraries);
        Assert.Equal("Dark", settings.Theme);

        // A second start finds the new library and does nothing
        Assert.Null(LibraryUpgrade.RunIn(local));
    }

    [Fact]
    public void Nothing_to_move_on_a_new_PC()
    {
        Assert.Null(LibraryUpgrade.RunIn(Ui.Temp("-empty")));
    }
}
