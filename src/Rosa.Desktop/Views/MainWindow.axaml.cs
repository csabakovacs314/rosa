using Rosa.Core.Text;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Collections;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Rosa.Core.Util;
using Rosa.Desktop.Map;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Views;

public partial class MainWindow : Window, IUiServices
{
    private MapController? _map;
    private readonly FolderWatcher _watcher = new();
    private bool _syncingGrid;
    private KeyModifiers _modifiers;

    /// <summary>The map logic, exposed for tests.</summary>
    public MapController? Map => _map;

    /// <summary>Remembered between runs; saved when the window closes.</summary>
    public AppSettings Settings { get; set; } = new();

    public MainWindow()
    {
        InitializeComponent();
        Closing += (_, _) => SaveSettings();
        Closed += (_, _) => _watcher.Dispose();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
        // Remember Ctrl and Shift for clicks on grid tiles (Button.Click does not carry them)
        AddHandler(PointerPressedEvent, (_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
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
            PhotoTiles.DoubleTapped += (_, _) => vm.OpenInspectorCommand.Execute(null);

            // 0.16.4: Delete removes the selected photos from ROSA (Ctrl+Z puts them back)
            void OnDeleteKey(object? sender, KeyEventArgs e)
            {
                if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && vm.RemoveFromLibraryCommand.CanExecute(null))
                {
                    vm.RemoveFromLibraryCommand.Execute(null);
                    e.Handled = true;
                }
            }

            PhotoGrid.KeyDown += OnDeleteKey;
            TileScroll.KeyDown += OnDeleteKey;
            // A click on the menu entry that is already selected must still open its list (in the view the user chose)
            LibraryList.Tapped += (_, _) => KeepListView(vm);
            SourceList.Tapped += (_, _) => KeepListView(vm);
            FolderList.Tapped += (_, _) => KeepListView(vm);
            WireMapPopup(vm);
            WireSelection(vm);
            WireDragToMap(vm);
            WireColumns(vm);
            vm.RestartRequested += Restart;
            vm.QuitRequested += Quit;
            WireMapKeys(vm);
            _watcher.FilesArrived += files => Dispatcher.UIThread.Post(() => vm.QueueImport(files));
            vm.PropertyChanged += (_, args) =>
            {
                switch (args.PropertyName)
                {
                    case nameof(MainViewModel.ShowNav):
                        ApplyLayout(Bounds.Width);
                        break;
                    case nameof(MainViewModel.IsPlacing):
                        MapView.Cursor = vm.IsPlacing ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
                        break;
                    case nameof(MainViewModel.IsTourOpen) when vm.IsTourOpen:
                        Dispatcher.UIThread.Post(() => TourNextButton.Focus(), DispatcherPriority.Input);
                        break;
                    case nameof(MainViewModel.IsSettingsOpen) when vm.IsSettingsOpen:
                        Dispatcher.UIThread.Post(() => SettingsSheet.FindControl<ComboBox>("ThemeBox")?.Focus(), DispatcherPriority.Input);
                        break;
                }
            };
            ApplyLayout(Width);
        }
    }

    private static void KeepListView(MainViewModel vm)
    {
        if (vm.IsMapView)
        {
            vm.ShowListCommand.Execute(null);
        }
    }

    // ----- Narrow windows: the filters fold away, the details get narrower -----

    public void ApplyLayout(double width)
    {
        if (DataContext is not MainViewModel vm || width <= 0)
        {
            return;
        }

        vm.IsCompact = width < 1060;
        LibraryGrid.ColumnDefinitions[0].Width = vm.ShowNav ? new GridLength(210) : new GridLength(0);
        LibraryGrid.ColumnDefinitions[2].Width = new GridLength(width < 1180 ? 300 : 360);
        ContentArea.Margin = new Thickness(vm.ShowNav ? 0 : 12, 12, 0, 12);
        SearchBox.Width = vm.IsCompact ? 190 : 240;
    }

    // ----- Selection in the list and the grid -----

    private void WireSelection(MainViewModel vm)
    {
        PhotoGrid.SelectionChanged += (_, e) =>
        {
            if (_syncingGrid)
            {
                return;
            }

            var selected = PhotoGrid.SelectedItems.OfType<PhotoItemViewModel>().ToList();
            var current = e.AddedItems.OfType<PhotoItemViewModel>().LastOrDefault() ?? PhotoGrid.SelectedItem as PhotoItemViewModel;
            if (current != null && !selected.Contains(current))
            {
                current = selected.LastOrDefault();
            }

            _syncingGrid = true;
            vm.SetSelection(selected, current);
            _syncingGrid = false;
        };
        vm.SelectionChanged += (_, _) =>
        {
            if (_syncingGrid)
            {
                return;
            }

            _syncingGrid = true;
            try
            {
                PhotoGrid.SelectedItems.Clear();
                foreach (var p in vm.SelectedItems)
                {
                    PhotoGrid.SelectedItems.Add(p);
                }

                if (vm.SelectedPhoto != null)
                {
                    if (vm.IsListView)
                    {
                        PhotoGrid.ScrollIntoView(vm.SelectedPhoto, null);
                    }
                    else if (vm.IsGridView && vm.Photos.IndexOf(vm.SelectedPhoto) is >= 0 and var i)
                    {
                        PhotoTiles.GetOrCreateElement(i).BringIntoView();
                    }
                }
            }
            finally
            {
                _syncingGrid = false;
            }
        };
    }

    /// <summary>A grid tile was clicked (or Enter/Space): Ctrl adds or removes it, Shift selects a range.</summary>
    private void OnTileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: PhotoItemViewModel item } || DataContext is not MainViewModel vm)
        {
            return;
        }

        if (_modifiers.HasFlag(KeyModifiers.Control))
        {
            vm.ToggleSelected(item);
        }
        else if (_modifiers.HasFlag(KeyModifiers.Shift))
        {
            vm.SelectRangeTo(item);
        }
        else
        {
            vm.SetSelection(new[] { item }, item);
        }
    }

    // ----- Map keyboard (WCAG 2.1.1) -----

    private void WireMapKeys(MainViewModel vm)
    {
        MapView.GotFocus += (_, _) => MapFocusRing.IsVisible = true;
        MapView.LostFocus += (_, _) => MapFocusRing.IsVisible = false;
        MapView.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (_map == null || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                return;
            }

            e.Handled = HandleMapKey(vm, e.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Keys on the focused map. Public for tests.</summary>
    public bool HandleMapKey(MainViewModel vm, Key key, bool shift = false)
    {
        switch (key)
        {
            case Key.Left: _map!.Pan(-1, 0); return true;
            case Key.Right: _map!.Pan(1, 0); return true;
            case Key.Up: _map!.Pan(0, -1); return true;
            case Key.Down: _map!.Pan(0, 1); return true;
            case Key.Add or Key.OemPlus: _map!.ZoomIn(); return true;
            case Key.Subtract or Key.OemMinus: _map!.ZoomOut(); return true;
            case Key.Home: _map!.ZoomToAll(); return true;
            case Key.PageDown: _map!.FocusPin(1); return true;
            case Key.PageUp: _map!.FocusPin(-1); return true;
            case Key.Enter when vm.MapPopup.IsOpen:
                vm.InspectFromPopupCommand.Execute(null);
                return true;
            case Key.Space when vm.MapPopup.IsOpen && vm.MapPopup.IsGroup:
                if (shift)
                {
                    vm.MapPopup.PreviousCommand.Execute(null);
                }
                else
                {
                    vm.MapPopup.NextCommand.Execute(null);
                }

                return true;
            default:
                return false;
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

        // 0.16.3: photos dropped on an open field day join it
        if (paths.Count > 0 && DataContext is MainViewModel { FieldDays.Screen.IsOpen: true } fvm && paths.All(File.Exists))
        {
            _ = fvm.FieldDays.Screen.AddPhotoFilesAsync(paths);
            return;
        }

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
            Settings.GridView = vm.IsGridView;
            SaveColumns();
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

    private void OnAttribution(object? sender, RoutedEventArgs e) =>
        OpenUrl((DataContext as MainViewModel)?.AttributionUrl ?? "https://www.openstreetmap.org/copyright");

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
            Title = L.T("Add photos"),
            AllowMultiple = true,
            FileTypeFilter = new[] { PhotoFiles, FilePickerFileTypes.All },
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickFolderAsync(string title = "Add a folder (subfolders are included)")
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = L.T(title),
            AllowMultiple = false,
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string extension, string typeName)
    {
        IStorageFolder? start = null;
        if (Settings.LastExportFolder is { } last && Directory.Exists(last))
        {
            start = await StorageProvider.TryGetFolderFromPathAsync(last);
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L.T(title),
            SuggestedStartLocation = start,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType(L.T(typeName)) { Patterns = new[] { "*." + extension } } },
        });
        var path = file?.TryGetLocalPath();
        if (path != null)
        {
            Settings.LastExportFolder = Path.GetDirectoryName(path);
        }

        return path;
    }

    public async Task<string?> PickFileAsync(string title, string extension, string typeName)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T(title),
            AllowMultiple = false,
            // "csv;xlsx" means several extensions of one kind of file
            FileTypeFilter = new[] { new FilePickerFileType(L.T(typeName)) { Patterns = extension.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(e => "*." + e).ToArray() }, FilePickerFileTypes.All },
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    // ----- Drag a photo onto the map (from the strip, the grid or the preview) -----

    private const string PhotoFormat = "Rosa.PhotoId";

    public static async Task StartPhotoDrag(PointerEventArgs e, long photoId)
    {
        var data = new DataObject();
        data.Set(PhotoFormat, photoId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Link);
    }

    /// <summary>
    /// A drag starts only after the pointer moved a few pixels with the button down, so clicks and
    /// double clicks keep working. idOf gets the control the press started on.
    /// </summary>
    public static void EnableDrag(Control host, Func<object?, long?> idOf)
    {
        Point? start = null;
        object? source = null;
        host.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(host).Properties.IsLeftButtonPressed)
            {
                start = e.GetPosition(host);
                source = e.Source;
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        host.AddHandler(PointerReleasedEvent, (_, _) => start = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        host.AddHandler(PointerMovedEvent, async (_, e) =>
        {
            if (start is not { } s || !e.GetCurrentPoint(host).Properties.IsLeftButtonPressed)
            {
                return;
            }

            var d = e.GetPosition(host) - s;
            if (Math.Abs(d.X) + Math.Abs(d.Y) < 8 || idOf(source) is not { } id)
            {
                return;
            }

            start = null;
            await StartPhotoDrag(e, id);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private static long? PhotoIdOf(object? source) =>
        source is StyledElement el ? (el.DataContext as PhotoItemViewModel)?.Id ?? (el.Parent is StyledElement pe ? PhotoIdOf(pe) : null) : null;

    private void WireDragToMap(MainViewModel vm)
    {
        EnableDrag(UnplacedStrip, PhotoIdOf);
        EnableDrag(PhotoTiles, PhotoIdOf);
        UnplacedStrip.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (PhotoIdOf(e.Source) is { } id && vm.UnplacedPhotos.FirstOrDefault(x => x.Id == id) is { } p)
            {
                vm.SetSelection(new[] { p }, p);
            }
        }, RoutingStrategies.Bubble);
        MapView.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.Data.Contains(PhotoFormat) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = e.Data.Contains(PhotoFormat);
        });
        MapView.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.Data.Get(PhotoFormat) is string id && _map != null)
            {
                var pos = e.GetPosition(MapView);
                var (lat, lon) = _map.LatLonAt(pos.X, pos.Y);
                vm.DropOnMap(long.Parse(id, System.Globalization.CultureInfo.InvariantCulture), lat, lon);
                e.Handled = true;
            }
        });
    }

    // ----- List columns, widths and grouping, remembered -----

    private DataGridCollectionView? _view;

    private void WireColumns(MainViewModel vm)
    {
        _view = new DataGridCollectionView(vm.Photos);
        PhotoGrid.ItemsSource = _view;
        foreach (var col in PhotoGrid.Columns)
        {
            var key = L.Key(col.Header as string);
            if (key.Length == 0)
            {
                continue;
            }

            col.IsVisible = key switch
            {
                "Match" => vm.SearchByContent,
                "Copies" => vm.StackSimilar,
                _ => !Settings.HiddenColumns.Contains(key),
            };
            if (Settings.ColumnWidths.TryGetValue(key, out var w) && w > 30)
            {
                col.Width = new DataGridLength(w);
            }
        }

        vm.PropertyChanged += (_, e) =>
        {
            // the match score shows while searching by content, the copies count while copies are stacked
            if (e.PropertyName == nameof(MainViewModel.SearchByContent))
            {
                PhotoGrid.Columns.First(c => L.Key(c.Header as string) == "Match").IsVisible = vm.SearchByContent;
            }
            else if (e.PropertyName == nameof(MainViewModel.StackSimilar))
            {
                PhotoGrid.Columns.First(c => L.Key(c.Header as string) == "Copies").IsVisible = vm.StackSimilar;
            }
        };

        var menu = new MenuFlyout();
        foreach (var col in PhotoGrid.Columns.Where(c => c.Header is string { Length: > 0 } h && L.Key(h) is not ("File" or "Match" or "Copies")))
        {
            var key = L.Key((string)col.Header!);
            var item = new MenuItem { Header = L.T(key), ToggleType = MenuItemToggleType.CheckBox, IsChecked = col.IsVisible };
            item.Click += (_, _) =>
            {
                col.IsVisible = !col.IsVisible;
                item.IsChecked = col.IsVisible;
                Settings.HiddenColumns.Remove(key);
                if (!col.IsVisible)
                {
                    Settings.HiddenColumns.Add(key);
                }
            };
            menu.Items.Add(item);
        }

        ColumnsButton.Flyout = menu;
        GroupBox.SelectedIndex = Math.Max(0, new[] { "None", "Day", "Month", "Country", "Species", "Camera", "Folder", "Check result" }.ToList().IndexOf(Settings.GroupBy));
        ApplyGroup();
        GroupBox.SelectionChanged += (_, _) =>
        {
            Settings.GroupBy = L.Key((GroupBox.SelectedItem as ComboBoxItem)?.Content as string ?? "None");
            ApplyGroup();
        };
    }

    private void ApplyGroup()
    {
        if (_view == null)
        {
            return;
        }

        _view.GroupDescriptions.Clear();
        var path = Settings.GroupBy switch
        {
            "Day" => nameof(PhotoItemViewModel.DayGroup),
            "Month" => nameof(PhotoItemViewModel.MonthGroup),
            "Country" => nameof(PhotoItemViewModel.CountryGroup),
            "Species" => nameof(PhotoItemViewModel.SpeciesGroup),
            "Camera" => nameof(PhotoItemViewModel.CameraGroup),
            "Folder" => nameof(PhotoItemViewModel.FolderGroup),
            "Check result" => nameof(PhotoItemViewModel.ResultGroup),
            _ => null,
        };
        if (path != null)
        {
            _view.GroupDescriptions.Add(new DataGridPathGroupDescription(path));
        }
    }

    private void SaveColumns()
    {
        foreach (var col in PhotoGrid.Columns)
        {
            if (col.Header is string { Length: > 0 } shown && col.ActualWidth > 30 && !col.Width.IsStar)
            {
                Settings.ColumnWidths[L.Key(shown)] = col.ActualWidth;
            }
        }
    }

    /// <summary>Another library was chosen: save, start a new copy of the app, close this one.</summary>
    private void Restart()
    {
        SaveSettings();
        App.Instance?.Dispose();
        App.Instance = null;
        if (Environment.ProcessPath is { } exe)
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
        }

        Close();
    }

    /// <summary>0.16.3: Settings > Storage deletes what is in use after ROSA has closed (a second Rosa.exe does it).</summary>
    private void Quit()
    {
        SaveSettings();
        App.Instance?.Dispose();
        App.Instance = null;
        Close();
    }

    public async Task<string?> PickLocationHistoryAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T("Choose a location history (GPX, Records.json, Timeline.json)"),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(L.T("Location history")) { Patterns = new[] { "*.gpx", "*.json" } },
                FilePickerFileTypes.All,
            },
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public void ApplyTheme(string theme)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        app.RequestedThemeVariant = theme switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        ThemeChanged();
    }

    /// <summary>The theme (or the Windows setting behind "System") changed: badges are coloured in code, so tell them.</summary>
    public void ThemeChanged()
    {
        ViewModels.Tone.Dark = ActualThemeVariant == ThemeVariant.Dark;
        (DataContext as MainViewModel)?.RefreshTheme();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActualThemeVariantProperty)
        {
            ThemeChanged();
        }
    }

    public void WatchFolders(IReadOnlyList<string> folders) => _watcher.Watch(folders);

    /// <summary>Brings the window to the front (a second start handed over its files).</summary>
    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = Settings.Maximized ? WindowState.Maximized : WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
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
            Title = L.T("Export to Excel"),
            SuggestedStartLocation = start,
            SuggestedFileName = suggestedName,
            DefaultExtension = "xlsx",
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType(L.T("Excel workbook")) { Patterns = new[] { "*.xlsx" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path != null)
        {
            Settings.LastExportFolder = Path.GetDirectoryName(path);
        }

        return path;
    }

    /// <summary>Tests answer dialogs here (title in, answer out) instead of showing a window.</summary>
    public static Func<string, bool>? ConfirmAnswer { get; set; }

    /// <summary>For tests: the last question's text.</summary>
    public static string? LastConfirmMessage { get; private set; }

    /// <summary>For tests: the last question's title.</summary>
    public static string? LastConfirmTitle { get; private set; }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText = "Cancel")
    {
        LastConfirmMessage = message;
        LastConfirmTitle = title;
        if (ConfirmAnswer is { } answer)
        {
            return answer(title);
        }

        // Microsoft dialog guidance: the title asks the question, the buttons name the actions.
        var result = false;
        var dialog = new Window
        {
            Title = L.T(title),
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

    /// <summary>For tests: receives the addresses that would open in the browser.</summary>
    public static Action<string>? UrlOpener { get; set; }

    public void OpenUrl(string url)
    {
        if (UrlOpener is { } open)
        {
            open(url);
            return;
        }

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
