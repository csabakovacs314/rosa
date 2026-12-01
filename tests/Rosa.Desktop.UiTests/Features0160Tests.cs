using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Rosa.Core.Import;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Core.Text;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.16.0: ROSA in Spanish: the language from the installer or Settings, every screen translated, exports in their own language.</summary>
public class Features0160Tests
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

    /// <summary>A library with the samples, its window made after the language was chosen (as App does).</summary>
    private static async Task<(MainWindow W, MainViewModel Vm, AppSettings Settings)> Library(AppSettings settings)
    {
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        FieldDayViewModel.NoPictures = true;
        Languages.Apply(settings, Application.Current);
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = 1440, Height = 900 };
        var vm = new MainViewModel(repo, w, settings);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1440);
        vm.FigureLayoutIndex = 0;
        return (w, vm, settings);
    }

    private static void End(MainWindow w, MainViewModel vm)
    {
        vm.FieldDays.Screen.Close();
        vm.FieldDays.WhenIdle().GetAwaiter().GetResult();
        w.Close();
        Languages.Reset(Application.Current);
        Languages.InstallerChoice = () => null;
        Languages.WindowsLanguage = () => "en";
    }

    /// <summary>Texts shown on screen that look like English words (for the language check).</summary>
    private static readonly Regex EnglishWords = new(@"\b(the|and|with|photos?|records?|species|field|plants?|add|open|save|choose|show|this|from|without|location|study|figure|map|settings|check|name|copy|day|days|not|none|all|stop|stops|undo|use|back|next|of|to|in|on|at|by|for|is|are)\b",
        RegexOptions.IgnoreCase);

    private static IEnumerable<string> ShownTexts(Visual root)
    {
        foreach (var v in root.GetVisualDescendants())
        {
            if (v is not Control c || !c.IsEffectivelyVisible)
            {
                continue;
            }

            if (v is TextBlock { Text: { Length: > 0 } t } tb && tb.FindAncestorOfType<TextBox>() == null && tb.FindAncestorOfType<AutoCompleteBox>() == null)
            {
                yield return t;
            }

            if (ToolTip.GetTip(c) is string tip)
            {
                yield return tip;
            }

            if (c is Button or ToggleButton or CheckBox or ComboBox or TextBox or AutoCompleteBox
                && ControlAutomationPeer.CreatePeerForElement(c).GetName() is { Length: > 0 } name)
            {
                yield return name;
            }
        }
    }

    [AvaloniaFact]
    public async Task Spanish_from_the_installer_on_every_screen()
    {
        // the installer wrote "spanish"; Settings have no language yet
        Languages.InstallerChoice = () => "spanish";
        Languages.WindowsLanguage = () => "en";
        var (w, vm, _) = await Library(new AppSettings());
        var shown = new List<(string Screen, string Text)>();
        try
        {
            Assert.Equal(L.Spanish, L.Ui);
            Assert.Equal(L.Spanish, L.Export);
            L.ClearMissing();
            void Look(string screen, string? shot = null)
            {
                Ui.Pump(6);
                shown.AddRange(ShownTexts(w).Select(t => (screen, t)));
                if (shot != null)
                {
                    Ui.Shot(w, shot);
                }
            }

            vm.GoHomeCommand.Execute(null);
            Look("home", "160-es-home.png");
            Assert.Contains(shown, s => s.Text == "Abrir jornadas de campo");

            var fd = vm.FieldDays;
            vm.OpenFieldDaysCommand.Execute(null);
            Look("field days: where", "161-es-field-where.png");
            await fd.ChooseLibraryCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.CanCopy, 20000), fd.PreviewText);
            fd.UseArea = true;
            Look("field days: which", "162-es-field-which.png");
            fd.UseArea = false;
            Assert.True(Ui.WaitFor(() => !fd.IsPreviewing && fd.CanCopy, 20000), fd.PreviewText);
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
            Look("field day screen", "163-es-field-screen.png");
            Assert.Contains(shown, s => s.Text == "Usar");
            Assert.Contains(shown, s => s.Text == "Dudosa (cf.)");

            // 0.16.1: the explanation of a missing location, and the Identify window
            if (fd.Screen.HasUnlocated)
            {
                await fd.Screen.WhyNoLocationCommand.ExecuteAsync(null);
                Look("field day: why", "163-es-field-why.png");
                fd.Screen.CloseWhyCommand.Execute(null);
            }

            fd.Screen.OpenIdentifyCommand.Execute(null);
            Ui.Pump(10);
            var identify = w.GetVisualDescendants().OfType<FieldDayView>().Single().Identify!;
            Assert.NotNull(identify);
            shown.AddRange(ShownTexts(identify).Select(t => ("identify", t)));
            Assert.StartsWith("Identificar planta 1 de ", identify.Title);
            Ui.Shot(identify, "163-es-identify.png");
            fd.Screen.CloseIdentifyCommand.Execute(null);
            Ui.Pump(4);
            fd.Screen.Close();

            vm.GoToLibraryCommand.Execute(null);
            Look("library", "164-es-library.png");
            vm.ShowGridCommand.Execute(null);
            Look("grid");
            vm.ShowMapCommand.Execute(null);
            Look("map");
            vm.ShowListCommand.Execute(null);
            vm.SelectedPhoto = vm.Photos.First(p => p.HasLocation);
            Look("details", "165-es-details.png");
            vm.OpenInspectorCommand.Execute(null);
            Look("inspector");
            vm.CloseInspectorCommand.Execute(null);
            vm.OpenSettingsCommand.Execute(null);
            Look("settings", "166-es-settings.png");
            vm.CloseSettingsCommand.Execute(null);
            vm.OpenFiguresCommand.Execute(null);
            var csv = Ui.Temp(".csv");
            Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
            File.WriteAllText(csv, Csv);
            vm.Figures.Import.Load(csv);
            Look("table import");
            vm.Figures.Import.ImportCommand.Execute(null);
            Look("figures studio", "167-es-figures.png");
            vm.Figures.SetLayoutCommand.Execute("Study");
            Look("figures study");
            vm.Figures.SetLayoutCommand.Execute("Wizard");
            Look("figures wizard");
            vm.Figures.SetLayoutCommand.Execute("Studio");

            // the caption and the figure are in the export language (here Spanish, from the interface)
            Assert.StartsWith("Registros de", vm.Figures.CaptionText);
            vm.CloseFiguresCommand.Execute(null);

            // what was asked for and had no translation, without names, numbers, files and places
            var left = L.Missing.Where(m => EnglishWords.IsMatch(m) && !m.Contains('\\') && !m.Contains('/')).Distinct().OrderBy(m => m).ToList();
            File.WriteAllLines(Path.Combine(Ui.OutDir, "160-es-untranslated.txt"), left);
            File.WriteAllLines(Path.Combine(Ui.OutDir, "160-es-missing-all.txt"), L.Missing.Distinct().OrderBy(m => m));
            Console.WriteLine($"ES: {shown.Count} texts shown, {left.Count} not translated");
            Assert.True(left.Count == 0, "Not translated:" + Environment.NewLine + string.Join(Environment.NewLine, left.Take(80)));

            // every control still has a name for screen readers
            Assert.DoesNotContain(shown, s => s.Text.Length == 0);
        }
        finally
        {
            End(w, vm);
        }
    }

    [AvaloniaFact]
    public async Task Settings_change_the_language_after_a_restart_and_exports_at_once()
    {
        Languages.InstallerChoice = () => null;
        Languages.WindowsLanguage = () => "en";
        var settings = new AppSettings();
        var (w, vm, _) = await Library(settings);
        try
        {
            Assert.Equal(L.English, L.Ui);
            vm.OpenSettingsCommand.Execute(null);
            Ui.Pump(5);
            Assert.Equal("en", vm.SelectedLanguage.Code);
            Assert.False(vm.LanguageRestartNeeded);
            var restarted = 0;
            vm.RestartRequested += () => restarted++;

            vm.SelectedLanguage = vm.LanguageOptions.First(o => o.Code == "es");
            Assert.Equal("es", settings.Language);
            Assert.True(vm.LanguageRestartNeeded);
            Ui.Pump(5);
            Ui.Shot(w, "168-settings-language.png");
            Assert.True(w.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RestartForLanguage").IsEffectivelyVisible);
            vm.RestartForLanguageCommand.Execute(null);
            Assert.Equal(1, restarted);
            // this window keeps speaking English until ROSA starts again
            Assert.Equal(L.English, L.Ui);

            // figures and tables: Spanish at once, for a paper in Spanish from an English interface
            vm.CloseSettingsCommand.Execute(null);
            vm.OpenFiguresCommand.Execute(null);
            var csv = Ui.Temp(".csv");
            Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
            File.WriteAllText(csv, Csv);
            vm.Figures.Import.Load(csv);
            vm.Figures.Import.ImportCommand.Execute(null);
            Assert.StartsWith("Records of", vm.Figures.CaptionText);
            vm.SelectedExportLanguage = vm.ExportLanguageOptions.First(o => o.Code == "es");
            Assert.Equal("es", settings.ExportLanguage);
            Assert.Equal(L.Spanish, L.Export);
            Assert.StartsWith("Registros de", vm.Figures.CaptionText);
            Assert.Contains("Spanish", vm.ExportLanguageText);
            var methods = vm.Figures.MethodsParagraph();
            Assert.Contains("El mapa muestra", methods);

            // back to "same as ROSA": English again
            vm.SelectedExportLanguage = vm.ExportLanguageOptions[0];
            Assert.Null(settings.ExportLanguage);
            Assert.Equal(L.English, L.Export);
            Assert.StartsWith("Records of", vm.Figures.CaptionText);
            vm.CloseFiguresCommand.Execute(null);
        }
        finally
        {
            End(w, vm);
        }
    }

    [AvaloniaFact]
    public void The_language_comes_from_Settings_then_the_installer_then_Windows()
    {
        try
        {
            Languages.InstallerChoice = () => null;
            Languages.WindowsLanguage = () => "es";
            Assert.Equal("es", Languages.Resolve(new AppSettings()));
            Languages.WindowsLanguage = () => "de";
            Assert.Equal("en", Languages.Resolve(new AppSettings()));
            Languages.InstallerChoice = () => "spanish";
            Assert.Equal("es", Languages.Resolve(new AppSettings()));
            Assert.Equal("en", Languages.Resolve(new AppSettings { Language = "en" }));
            Languages.InstallerChoice = () => "english";
            Languages.WindowsLanguage = () => "es";
            Assert.Equal("en", Languages.Resolve(new AppSettings()));
            Assert.Equal("es", Languages.Resolve(new AppSettings { Language = "es" }));
            Assert.Equal("es", Languages.ResolveExport(new AppSettings(), "es"));
            Assert.Equal("en", Languages.ResolveExport(new AppSettings { ExportLanguage = "en" }, "es"));
        }
        finally
        {
            Languages.InstallerChoice = () => null;
            Languages.WindowsLanguage = () => "en";
        }
    }
}
