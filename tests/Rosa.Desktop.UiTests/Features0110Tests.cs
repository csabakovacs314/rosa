using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Rosa.Core.Figures;
using Rosa.Core.Import;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.11.0: own species lists, island areas and the Irish lists in studies, invasive marks in the legend, accessibility audit.</summary>
public class Features0110Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private const string Csv = """
        Species;Grid ref;Date
        Impatiens glandulifera;W 6720 7180;20/07/2024
        Buddleja davidii;W 7570 6870;12/06/2024
        Sander lucioperca;W 6110 7470;22/07/2025
        """;

    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo)> Library(double width = 1440)
    {
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = width, Height = 900 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(width);
        vm.FigureLayoutIndex = 0;
        return (w, vm, repo);
    }

    private static void ImportCsv(FiguresViewModel f)
    {
        var csv = Ui.Temp(".csv");
        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        File.WriteAllText(csv, Csv);
        f.Import.Load(csv);
        f.Import.ImportCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Own_list_from_Settings_shows_in_the_study_and_the_legend_marks_invasive_species()
    {
        var (w, vm, _) = await Library();
        vm.OpenFiguresCommand.Execute(null);
        var f = vm.Figures;
        ImportCsv(f);
        Assert.Equal(3, f.Groups.Count);

        // the Irish watch list (zander is not recorded in Ireland yet)
        var zander = f.Groups.First(g => g.Name == "Sander lucioperca");
        Assert.Equal(NameMatch.OtherOrganism, zander.Check!.Match);
        Assert.False(zander.NameNeedsAttention);
        Assert.True(zander.IsInvasive);
        Assert.Contains("Watch list", zander.StatusText);

        // Butterfly-bush is on no built-in Irish list: add a medium impact list in Settings
        var buddleja = f.Groups.First(g => g.Name == "Buddleja davidii");
        Assert.DoesNotContain(buddleja.Statuses, s => s.ListCode == "U");
        var list = Ui.Temp(".csv");
        File.WriteAllText(list, "Scientific name,Impact\nBuddleja davidii,Medium\nPrunus laurocerasus,High\n");
        vm.OpenSettingsCommand.Execute(null);
        vm.LoadPendingList(list);
        Assert.True(vm.IsAddingList);
        Assert.StartsWith("2 names read, 2 with an impact", vm.PendingListSummary);
        vm.PendingListName = "Ireland medium impact (my list)";
        vm.PendingListArea = vm.ListAreas.First(a => a.Code == "IE-ISLAND");
        Ui.Pump(5);
        Ui.Shot(w, "110-settings-add-list.png");
        vm.SavePendingListCommand.Execute(null);
        try
        {
            Assert.False(vm.IsAddingList);
            var item = Assert.Single(vm.SpeciesLists, l => l.Name == "Ireland medium impact (my list)");
            Assert.Contains("1 medium impact", item.Detail);
            Assert.Contains("the island of Ireland", item.Detail);
            vm.CloseSettingsCommand.Execute(null);

            buddleja = f.Groups.First(g => g.Name == "Buddleja davidii");
            var mine = Assert.Single(buddleja.Statuses, s => s.ListCode == "U");
            Assert.Equal("Medium impact", mine.Category);
            Assert.Contains("Ireland medium impact (my list)", buddleja.StatusText);

            // the legend: an asterisk after the invasive species and a footnote; the caption says the same
            f.Spec!.MarkInvasive = true;
            Ui.Pump(5);
            var input = f.CurrentInput!;
            Assert.Equal("*", input.MarkOf("Impatiens glandulifera"));
            Assert.Equal("*", input.MarkOf("Buddleja davidii"));
            Assert.StartsWith("* Invasive in Ireland (", input.MarkNote);
            Assert.DoesNotContain("island of Ireland", input.MarkNote);
            Assert.Contains("more)", input.MarkNote);
            Assert.Contains("* Invasive in", f.CaptionText);
            var png = FigureRenderer.Png(input, out var layout);
            Assert.True(png.Length > 20_000 && layout.Items.ContainsKey("legend"));
            File.WriteAllBytes(Path.Combine(Ui.OutDir, "111-legend-marks.png"), png);
            Ui.Shot(w, "112-studio-marks.png");

            f.Spec.MarkInvasive = false;
            Assert.Null(f.CurrentInput!.Marks);
        }
        finally
        {
            foreach (var l in SpeciesIndex.Shared!.UserLists.Where(l => l.Name == "Ireland medium impact (my list)").ToList())
            {
                SpeciesIndex.Shared.RemoveUserList(l);
            }
        }
    }

    // ----- Accessibility (WCAG 2.2: 4.1.2 name, 1.4.3 and 1.4.11 contrast) -----

    /// <summary>Every visible control a person can use has a name a screen reader can say (Narrator reads the same automation name).</summary>
    private static int _checked;

    private static List<string> Unnamed(Visual root)
    {
        var missing = new List<string>();
        foreach (var v in root.GetVisualDescendants().Prepend(root))
        {
            if (v is not Control c || !c.IsEffectivelyVisible)
            {
                continue;
            }

            if (c is not (Button or ToggleButton or CheckBox or ComboBox or TextBox or AutoCompleteBox or Slider or NumericUpDown or RadioButton))
            {
                continue;
            }

            // parts of composite controls (the text box inside a NumericUpDown or AutoCompleteBox, spinner buttons, the track of a slider) are named by their owner
            if (c.TemplatedParent is NumericUpDown or AutoCompleteBox or ComboBox or ButtonSpinner or CalendarDatePicker or ScrollBar or Expander or DataGrid or Slider
                || c.FindAncestorOfType<DataGrid>() != null || c.FindAncestorOfType<ScrollBar>() != null)
            {
                continue;
            }

            _checked++;
            var name = ControlAutomationPeer.CreatePeerForElement(c).GetName();
            if (string.IsNullOrWhiteSpace(name))
            {
                var where = string.Join(" < ", c.GetVisualAncestors().OfType<Control>().Where(a => !string.IsNullOrEmpty(a.Name)).Take(2).Select(a => a.Name));
                missing.Add($"{c.GetType().Name}{(string.IsNullOrEmpty(c.Name) ? "" : "#" + c.Name)} in {where} (tooltip: {ToolTip.GetTip(c)})");
            }
        }

        return missing;
    }

    [AvaloniaFact]
    public async Task Every_control_has_an_accessible_name_on_every_screen()
    {
        var (w, vm, _) = await Library();
        _checked = 0;
        var missing = new List<string>();
        void Check(string screen)
        {
            Ui.Pump(5);
            missing.AddRange(Unnamed(w).Select(m => $"{screen}: {m}"));
        }

        vm.GoHomeCommand.Execute(null);
        Check("home");
        // 0.15.0: field days, both steps of the dialog and the screen
        var fd = vm.FieldDays;
        vm.OpenFieldDaysCommand.Execute(null);
        Assert.True(fd.IsWhere);
        Check("field days: where");
        await fd.ChooseLibraryCommand.ExecuteAsync(null);
        Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.CanCopy, 20000), fd.PreviewText);
        fd.UseArea = true;
        Check("field days: which");
        fd.UseArea = false;
        Assert.True(Ui.WaitFor(() => !fd.IsPreviewing && fd.CanCopy, 20000), fd.PreviewText);
        await fd.CopyAndScanCommand.ExecuteAsync(null);
        Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
        Check("field day screen");
        fd.Screen.Close();
        vm.GoToLibraryCommand.Execute(null);
        Check("library");
        vm.ShowGridCommand.Execute(null);
        Check("grid");
        vm.ShowMapCommand.Execute(null);
        Check("map");
        vm.ShowListCommand.Execute(null);
        vm.SelectedPhoto = vm.Photos.First(p => p.HasLocation);
        Check("details");
        vm.OpenSettingsCommand.Execute(null);
        Check("settings");
        vm.CloseSettingsCommand.Execute(null);
        vm.OpenFiguresCommand.Execute(null);
        ImportCsv(vm.Figures);
        Check("figures studio");
        vm.Figures.Groups.First().NameSpeciesCommand.Execute(null);
        Assert.True(vm.Figures.Naming.IsOpen);
        Check("name the species");
        vm.Figures.Naming.CloseCommand.Execute(null);
        vm.Figures.SetLayoutCommand.Execute("Study");
        Check("figures study");
        vm.Figures.SetLayoutCommand.Execute("Studio");
        vm.CloseFiguresCommand.Execute(null);

        Console.WriteLine($"A11Y: {_checked} controls checked");
        Assert.True(_checked > 150, $"the audit only saw {_checked} controls");
        Assert.True(missing.Count == 0, "Controls without an accessible name:" + Environment.NewLine + string.Join(Environment.NewLine, missing.Distinct()));
    }

    private static double Luminance(Color c)
    {
        static double Ch(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    private static double Ratio(Color a, Color b)
    {
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Text_and_badge_colours_have_enough_contrast(string theme)
    {
        var app = Application.Current!;
        var variant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Color Get(string key)
        {
            Assert.True(app.TryGetResource(key, variant, out var o), key);
            return ((ISolidColorBrush)o!).Color;
        }

        // text 4.5:1 (WCAG 1.4.3); every pair the app draws text on
        var pairs = new (string Fg, string Bg)[]
        {
            ("TextPrimaryBrush", "PageBrush"), ("TextPrimaryBrush", "SurfaceBrush"), ("TextSecondaryBrush", "PageBrush"),
            ("TextSecondaryBrush", "SurfaceBrush"), ("TextBodySecondaryBrush", "SurfaceBrush"), ("AccentTextBrush", "SurfaceBrush"),
            ("ErrorTextBrush", "ErrorCardBrush"), ("TextPrimaryBrush", "WarnBarBrush"), ("TextPrimaryBrush", "InfoBarBrush"),
            ("TextPrimaryBrush", "SelectedBrush"), ("TextSecondaryBrush", "SelectedBrush"), ("TextPrimaryBrush", "StatusBarBrush"),
        };
        var low = pairs.Select(p => (p, r: Ratio(Get(p.Fg), Get(p.Bg)))).Where(x => x.r < 4.5).Select(x => $"{x.p.Fg} on {x.p.Bg}: {x.r:0.00}").ToList();

        // badge borders and other parts 3:1 against the page (WCAG 1.4.11)
        var ui = new (string Fg, string Bg)[] { ("BorderStrongBrush", "SurfaceBrush"), ("BorderStrongBrush", "PageBrush") };
        low.AddRange(ui.Select(p => (p, r: Ratio(Get(p.Fg), Get(p.Bg)))).Where(x => x.r < 3).Select(x => $"{x.p.Fg} on {x.p.Bg}: {x.r:0.00} (needs 3)"));
        Assert.True(low.Count == 0, $"{theme}: " + string.Join("; ", low));
    }
}

