using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PhotoLocator.Core.Util;
using PhotoLocator.Desktop.Map;
using PhotoLocator.Desktop.Services;
using PhotoLocator.Desktop.ViewModels;

namespace PhotoLocator.Desktop.Views;

public partial class MainWindow : Window, IUiServices
{
    private MapController? _map;

    /// <summary>The map logic, exposed for tests.</summary>
    public MapController? Map => _map;

    /// <summary>Remembered between runs; saved when the window closes.</summary>
    public AppSettings Settings { get; set; } = new();

    public MainWindow()
    {
        InitializeComponent();
        Closing += (_, _) => SaveSettings();
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm && _map == null)
        {
            MapView.Map = new Mapsui.Map();
            _map = new MapController(MapView.Map, vm);
            PhotoGrid.DoubleTapped += (_, _) => vm.OpenInspectorCommand.Execute(null);
            // A click on the menu entry that is already selected must still open its list
            LibraryList.Tapped += (_, _) => vm.ShowListCommand.Execute(null);
            SourceList.Tapped += (_, _) => vm.ShowListCommand.Execute(null);
            WireMapPopup(vm);
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.SelectedPhoto) && vm.SelectedPhoto != null)
                {
                    PhotoGrid.ScrollIntoView(vm.SelectedPhoto, null);
                }
            };
        }
    }

    // ----- Drag and drop (rule E1) -----

    private static IReadOnlyList<string> DroppedPaths(DragEventArgs e) =>
#pragma warning disable CS0618 // Data/GetFiles is the stable API across Avalonia 11.x
        e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? new List<string>();
#pragma warning restore CS0618

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        var ok = DroppedPaths(e).Count > 0 && DataContext is MainViewModel { IsIdle: true };
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = ok;
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = DropOverlay.IsVisible ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDragLeave(object? sender, DragEventArgs e) => DropOverlay.IsVisible = false;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        var paths = DroppedPaths(e);
        if (paths.Count > 0 && DataContext is MainViewModel vm && vm.ImportPathsCommand.CanExecute(paths))
        {
            vm.ImportPathsCommand.Execute(paths);
        }
    }

    // ----- Remembered settings -----

    /// <summary>Restores size and position, but only onto a screen that still exists.</summary>
    public void ApplySettings(AppSettings settings)
    {
        Settings = settings;
        if (settings.WindowWidth is >= 960 and var w && settings.WindowHeight is >= 600 and var h)
        {
            Width = w;
            Height = h;
        }

        if (settings.WindowX is { } x && settings.WindowY is { } y)
        {
            var point = new PixelPoint((int)x, (int)y);
            if (Screens.All.Any(sc => sc.WorkingArea.Contains(point + new PixelPoint(40, 40))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = point;
            }
        }

        if (settings.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SaveSettings()
    {
        Settings.Maximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            Settings.WindowX = Position.X;
            Settings.WindowY = Position.Y;
            Settings.WindowWidth = Width;
            Settings.WindowHeight = Height;
        }

        if (DataContext is MainViewModel vm)
        {
            Settings.MapView = vm.IsMapView;
            Settings.Filter = vm.SelectedNav?.Filter.ToString();
        }

        Settings.Save();
    }

    // ----- Map photo card -----

    private readonly Avalonia.Threading.DispatcherTimer _popupHideTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    private void WireMapPopup(MainViewModel vm)
    {
        var popup = vm.MapPopup;
        _popupHideTimer.Tick += (_, _) =>
        {
            _popupHideTimer.Stop();
            popup.HideIfUnused();
        };

        void ScheduleHideCheck()
        {
            _popupHideTimer.Stop();
            _popupHideTimer.Start();
        }

        // handledEventsToo: the map control handles pointer events itself
        MapView.AddHandler(PointerMovedEvent, (_, e) =>
        {
            var p = e.GetPosition(MapView);
            _map?.PointerAt(p.X, p.Y);
            ScheduleHideCheck();
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        MapView.PointerExited += (_, _) =>
        {
            popup.PointerLeftPin();
            ScheduleHideCheck();
        };
        MapPopupCard.PointerEntered += (_, _) => popup.PointerOnCard = true;
        MapPopupCard.PointerExited += (_, _) =>
        {
            popup.PointerOnCard = false;
            ScheduleHideCheck();
        };

        popup.AnchorChanged += (_, _) => PlacePopup();
        popup.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MapPopupViewModel.IsOpen) or nameof(MapPopupViewModel.IsPinned))
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(PlacePopup, Avalonia.Threading.DispatcherPriority.Render);
            }
        };
        MapPopupCard.SizeChanged += (_, _) => PlacePopup();
        PopupLayer.SizeChanged += (_, _) => PlacePopup();
        _map!.ViewportMoved += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(PlacePopup);
    }

    /// <summary>Puts the card beside its pin: right of it if there is room, else left; never outside the map.</summary>
    public void PlacePopup()
    {
        if (_map == null || DataContext is not MainViewModel vm || !vm.MapPopup.IsOpen)
        {
            return;
        }

        var (x, y) = _map.ScreenOf(vm.MapPopup.WorldX, vm.MapPopup.WorldY);
        var w = PopupLayer.Bounds.Width;
        var h = PopupLayer.Bounds.Height;
        var cw = MapPopupCard.Bounds.Width > 0 ? MapPopupCard.Bounds.Width : MapPopupCard.Width;
        var ch = MapPopupCard.Bounds.Height > 0 ? MapPopupCard.Bounds.Height : 380;
        var onScreen = x >= 0 && y >= 0 && x <= w && y <= h;
        MapPopupCard.Opacity = onScreen ? 1 : 0;
        MapPopupCard.IsHitTestVisible = onScreen;
        var left = x + 20 + cw <= w - 8 ? x + 20 : x - 20 - cw;
        var top = Math.Clamp(y - ch / 2, 8, Math.Max(8, h - ch - 8));
        Canvas.SetLeft(MapPopupCard, Math.Max(8, left));
        Canvas.SetTop(MapPopupCard, top);
    }

    // ----- Map buttons -----

    private void OnZoomIn(object? sender, RoutedEventArgs e) => _map?.ZoomIn();

    private void OnZoomOut(object? sender, RoutedEventArgs e) => _map?.ZoomOut();

    private void OnZoomAll(object? sender, RoutedEventArgs e) => _map?.ZoomToAll();

    private void OnAttribution(object? sender, RoutedEventArgs e) => OpenUrl("https://www.openstreetmap.org/copyright");

    // ----- IUiServices -----

    private static readonly FilePickerFileType PhotoFiles = new("Photos")
    {
        Patterns = SupportedFiles.Extensions.Select(x => "*" + x).ToArray(),
        MimeTypes = new[] { "image/*" },
    };

    public async Task<IReadOnlyList<string>> PickPhotosAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add photos",
            AllowMultiple = true,
            FileTypeFilter = new[] { PhotoFiles, FilePickerFileTypes.All },
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Add a folder (subfolders are included)",
            AllowMultiple = false,
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickExcelSavePathAsync(string suggestedName)
    {
        IStorageFolder? start = null;
        if (Settings.LastExportFolder is { } last && Directory.Exists(last))
        {
            start = await StorageProvider.TryGetFolderFromPathAsync(last);
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export to Excel",
            SuggestedStartLocation = start,
            SuggestedFileName = suggestedName,
            DefaultExtension = "xlsx",
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType("Excel workbook") { Patterns = new[] { "*.xlsx" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path != null)
        {
            Settings.LastExportFolder = Path.GetDirectoryName(path);
        }

        return path;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText = "Cancel")
    {
        // Microsoft dialog guidance: the title asks the question, the buttons name the actions.
        var result = false;
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var confirm = new Button { Content = confirmText, Classes = { "accent", "cmd" }, MinWidth = 120 };
        var cancel = new Button { Content = cancelText, Classes = { "cmd" }, MinWidth = 100, IsCancel = true };
        confirm.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { confirm, cancel },
                },
            },
        };
        dialog.Opened += (_, _) => cancel.Focus(); // safe default for a destructive action
        await dialog.ShowDialog(this);
        return result;
    }

    public async Task CopyTextAsync(string text)
    {
        if (Clipboard != null)
        {
            await Clipboard.SetTextAsync(text);
        }
    }

    public void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // No browser available: ignore, the URL is also in the Excel export.
        }
    }

    public void OpenFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // No app registered for this file type
        }
    }

    public void ShowInFolder(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
            }
            else if (Path.GetDirectoryName(path) is { } dir)
            {
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
        }
        catch (Exception)
        {
            // Explorer not available
        }
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    public void ShowOnMap(long photoId) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _map?.ShowPhoto(photoId), Avalonia.Threading.DispatcherPriority.Background);

    public void ZoomMapToAll() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _map?.ZoomToAll(), Avalonia.Threading.DispatcherPriority.Background);
}
