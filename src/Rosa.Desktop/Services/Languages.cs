using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Rosa.Core.Text;
using Rosa.Desktop.Loc;

namespace Rosa.Desktop.Services;

/// <summary>
/// 0.16.0: which language ROSA speaks. In order: the choice in Settings, the language picked in the installer
/// (HKCU\Software\ROSA\Language), the language of Windows, English.
/// </summary>
public static class Languages
{
    /// <summary>For tests: what the installer wrote, instead of the registry.</summary>
    public static Func<string?> InstallerChoice { get; set; } = ReadInstaller;

    /// <summary>For tests: the language of Windows.</summary>
    public static Func<string> WindowsLanguage { get; set; } = () => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName;

    public static string Resolve(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.Language))
        {
            return L.Normalize(settings.Language);
        }

        if (InstallerChoice() is { Length: > 0 } installed)
        {
            return L.Normalize(installed);
        }

        return WindowsLanguage() == "es" ? L.Spanish : L.English;
    }

    /// <summary>The export language: its own choice, or the interface language.</summary>
    public static string ResolveExport(AppSettings settings, string ui) =>
        string.IsNullOrWhiteSpace(settings.ExportLanguage) ? ui : L.Normalize(settings.ExportLanguage);

    /// <summary>Sets both languages before the window is made; a translated interface also shows plain strings in lists translated.</summary>
    public static void Apply(AppSettings settings, Application? app)
    {
        var ui = Resolve(settings);
        L.SetUi(ui);
        L.SetExport(ResolveExport(settings, ui));
        if (app != null && !L.IsEnglishUi && !app.DataTemplates.OfType<StringTemplate>().Any())
        {
            app.DataTemplates.Add(new StringTemplate());
        }
    }

    /// <summary>Back to English and no string template (tests that switched the language).</summary>
    public static void Reset(Application? app)
    {
        L.SetUi(L.English);
        L.SetExport(L.English);
        foreach (var t in app?.DataTemplates.OfType<StringTemplate>().ToList() ?? new List<StringTemplate>())
        {
            app!.DataTemplates.Remove(t);
        }
    }

    private static string? ReadInstaller()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\ROSA");
            return key?.GetValue("Language") as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Plain strings shown by lists and buttons (a ComboBox of choices without a template) in the interface language.</summary>
    private sealed class StringTemplate : IDataTemplate
    {
        public Control? Build(object? param) => new TextBlock { [!TextBlock.TextProperty] = new Binding(".") { Converter = Tr.Ui } };

        public bool Match(object? data) => data is string;
    }
}
