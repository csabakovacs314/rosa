using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Text;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>A language in Settings: its code ("" for "same as ROSA") and its name in that language.</summary>
public sealed record LanguageOption(string Code, string Name);

/// <summary>
/// 0.16.0: the languages in Settings. The interface language takes effect after a restart (every view is made in
/// one language); the language of figures, captions, tables and reports takes effect at once.
/// </summary>
public partial class MainViewModel
{
    public IReadOnlyList<LanguageOption> LanguageOptions { get; } =
        L.Languages.Select(l => new LanguageOption(l.Code, l.Name)).ToList();

    public IReadOnlyList<LanguageOption> ExportLanguageOptions { get; } =
        new[] { new LanguageOption("", "Same as ROSA") }.Concat(L.Languages.Select(l => new LanguageOption(l.Code, l.Name))).ToList();

    public LanguageOption SelectedLanguage
    {
        get => LanguageOptions.FirstOrDefault(o => o.Code == (string.IsNullOrWhiteSpace(Settings.Language) ? L.Ui : L.Normalize(Settings.Language))) ?? LanguageOptions[0];
        set
        {
            if (value == null || value.Code == SelectedLanguage.Code && !string.IsNullOrWhiteSpace(Settings.Language))
            {
                return;
            }

            Settings.Language = value.Code;
            Settings.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(LanguageRestartNeeded));
            if (string.IsNullOrWhiteSpace(Settings.ExportLanguage))
            {
                OnPropertyChanged(nameof(SelectedExportLanguage));
            }
        }
    }

    /// <summary>The chosen interface language is not the one this window was made in.</summary>
    public bool LanguageRestartNeeded => SelectedLanguage.Code != L.Ui;

    public LanguageOption SelectedExportLanguage
    {
        get => ExportLanguageOptions.FirstOrDefault(o => o.Code == (Settings.ExportLanguage ?? "")) ?? ExportLanguageOptions[0];
        set
        {
            if (value == null || value.Code == (Settings.ExportLanguage ?? ""))
            {
                return;
            }

            Settings.ExportLanguage = value.Code.Length == 0 ? null : value.Code;
            Settings.Save();
            // "same as ROSA" follows the language this window speaks; a new interface language counts after the restart
            L.SetExport(Languages.ResolveExport(Settings, L.Ui));
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExportLanguageText));
            Figures.LanguageChanged();
        }
    }

    /// <summary>What the export choice means now.</summary>
    public string ExportLanguageText => L.Export == L.Spanish
        ? "Figures, captions, the methods paragraph, Excel tables, voucher sheets and PDF reports are written in Spanish. Darwin Core files stay in English, as the standard asks."
        : "Figures, captions, the methods paragraph, Excel tables, voucher sheets and PDF reports are written in English.";

    [RelayCommand]
    private void RestartForLanguage() => RestartRequested?.Invoke();
}
