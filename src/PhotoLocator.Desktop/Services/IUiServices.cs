namespace PhotoLocator.Desktop.Services;

/// <summary>Things the view model needs from the window (pickers, clipboard, dialogs, map).</summary>
public interface IUiServices
{
    Task<IReadOnlyList<string>> PickPhotosAsync();
    Task<string?> PickFolderAsync();
    Task<string?> PickExcelSavePathAsync(string suggestedName);
    Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText = "Cancel");
    Task CopyTextAsync(string text);
    void OpenUrl(string url);
    void OpenFile(string path);
    void ShowInFolder(string path);
    void FocusSearch();
    void ShowOnMap(long photoId);
    void ZoomMapToAll();
}
