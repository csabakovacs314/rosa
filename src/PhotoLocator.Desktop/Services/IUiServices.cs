namespace PhotoLocator.Desktop.Services;

/// <summary>Things the view model needs from the window (pickers, clipboard, dialogs, map, theme).</summary>
public interface IUiServices
{
    Task<IReadOnlyList<string>> PickPhotosAsync();
    Task<string?> PickFolderAsync(string title = "Add a folder (subfolders are included)");
    Task<string?> PickExcelSavePathAsync(string suggestedName);
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension, string typeName);
    Task<string?> PickLocationHistoryAsync();
    Task<string?> PickFileAsync(string title, string extension, string typeName);
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText = "Cancel");
    Task CopyTextAsync(string text);
    void OpenUrl(string url);
    void OpenFile(string path);
    void ShowInFolder(string path);
    void FocusSearch();
    void ShowOnMap(long photoId);
    void ZoomMapToAll();

    /// <summary>"System", "Light" or "Dark".</summary>
    void ApplyTheme(string theme);

    void WatchFolders(IReadOnlyList<string> folders);
}
