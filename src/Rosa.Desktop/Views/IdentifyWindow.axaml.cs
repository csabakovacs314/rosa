using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Views;

/// <summary>
/// 0.16.1: the Identify window, a window of its own on the plant selected on the field day screen. The first time it
/// takes about 90 % of the screen it opens on; after that it comes back where it was left, at that size. Keys as on
/// the field day screen, plus + and - zoom, 0 fit, L loupe, Esc ends a comparison or closes the window.
/// </summary>
public partial class IdentifyWindow : Window
{
    private const double LoupeZoom = 3;
    private AppSettings? _settings;
    private FieldDayViewModel? _vm;

    public IdentifyWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Stage.PointerMoved += (_, e) => MoveLoupe(e.GetPosition(Stage));
        Stage.PointerExited += (_, _) => Loupe.IsVisible = false;
        IdLoupe.IsCheckedChanged += (_, _) => Loupe.IsVisible = false;
        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= OnVmChanged;
                _vm.NameReset -= ResetBox;
            }

            _vm = DataContext as FieldDayViewModel;
            if (_vm != null)
            {
                _vm.PropertyChanged += OnVmChanged;
                _vm.NameReset += ResetBox;
            }
        };
        Opened += (_, _) => Dispatcher.UIThread.Post(() => IdUse.Focus(), DispatcherPriority.Background);
        Closing += (_, _) => SavePlace();
        Closed += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.PropertyChanged -= OnVmChanged;
                _vm.NameReset -= ResetBox;
            }
        };
    }

    /// <summary>Size and place: as left last time if that is still on a screen, else about 90 % of the owner's screen.</summary>
    public void Place(Window? owner, AppSettings settings)
    {
        _settings = settings;
        var screen = owner?.Screens.ScreenFromWindow(owner) ?? Screens.Primary;
        if (settings.IdentifyWidth is >= 900 and var w && settings.IdentifyHeight is >= 600 and var h &&
            settings.IdentifyX is { } x && settings.IdentifyY is { } y &&
            Screens.All.Any(sc => sc.WorkingArea.Contains(new PixelPoint((int)x + 40, (int)y + 40))))
        {
            Width = w;
            Height = h;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint((int)x, (int)y);
        }
        else if (screen != null)
        {
            var area = screen.WorkingArea;
            var scale = screen.Scaling > 0 ? screen.Scaling : 1;
            Width = Math.Max(MinWidth, area.Width / scale * 0.9);
            Height = Math.Max(MinHeight, area.Height / scale * 0.9);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(area.X + (int)(area.Width * 0.05), area.Y + (int)(area.Height * 0.05));
        }

        if (settings.IdentifyMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SavePlace()
    {
        if (_settings is not { } s)
        {
            return;
        }

        s.IdentifyMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            s.IdentifyX = Position.X;
            s.IdentifyY = Position.Y;
            s.IdentifyWidth = Width;
            s.IdentifyHeight = Height;
        }

        try
        {
            s.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the place is only a convenience
        }
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FieldDayViewModel.SelectedPhoto):
                Dispatcher.UIThread.Post(() => Zoom.ResetMatrix(), DispatcherPriority.Background);
                break;
            case nameof(FieldDayViewModel.IsComparing):
                PhotoGrid.ColumnDefinitions[1].Width = _vm?.IsComparing == true ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                Dispatcher.UIThread.Post(() => Zoom.ResetMatrix(), DispatcherPriority.Background);
                break;
        }
    }

    /// <summary>The next plant is up: the name box forgets the last choice and shows this plant's name.</summary>
    private void ResetBox()
    {
        IdNameBox.SelectedItem = null;
        IdNameBox.ItemsSource = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm is { } vm && IdNameBox.Text != vm.Species)
            {
                IdNameBox.SelectedItem = null;
                IdNameBox.Text = vm.Species;
            }
        }, DispatcherPriority.Background);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_vm is not { } vm)
        {
            return;
        }

        if (e.Key == Key.Escape && !IdNameBox.IsDropDownOpen)
        {
            if (vm.IsComparing)
            {
                vm.CloseCompareCommand.Execute(null);
            }
            else
            {
                vm.CloseIdentifyCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }

        if (!FieldKeys.InText(e) && e.KeyModifiers == KeyModifiers.None)
        {
            switch (e.Key)
            {
                case Key.Add or Key.OemPlus:
                    Zoom.ZoomIn();
                    e.Handled = true;
                    return;
                case Key.Subtract or Key.OemMinus:
                    Zoom.ZoomOut();
                    e.Handled = true;
                    return;
                case Key.D0 or Key.NumPad0:
                    Zoom.ResetMatrix();
                    e.Handled = true;
                    return;
                case Key.L:
                    IdLoupe.IsChecked = IdLoupe.IsChecked != true;
                    e.Handled = true;
                    return;
            }
        }

        FieldKeys.Handle(vm, e, IdNameBox);
    }

    private void OnFit(object? sender, RoutedEventArgs e) => Zoom.ResetMatrix();

    private void OnZoomIn(object? sender, RoutedEventArgs e) => Zoom.ZoomIn();

    private void OnZoomOut(object? sender, RoutedEventArgs e) => Zoom.ZoomOut();

    private void MoveLoupe(Point p)
    {
        if (IdLoupe.IsChecked != true || IdPicture.Source == null || IdPicture.Bounds.Width <= 0)
        {
            Loupe.IsVisible = false;
            return;
        }

        var ip = Stage.TranslatePoint(p, IdPicture);
        if (ip is not { } q || q.X < 0 || q.Y < 0 || q.X > IdPicture.Bounds.Width || q.Y > IdPicture.Bounds.Height)
        {
            Loupe.IsVisible = false;
            return;
        }

        var scale = Zoom.ZoomX * LoupeZoom;
        LoupeImage.Width = IdPicture.Bounds.Width * scale;
        LoupeImage.Height = IdPicture.Bounds.Height * scale;
        Canvas.SetLeft(LoupeImage, Loupe.Width / 2 - q.X * scale);
        Canvas.SetTop(LoupeImage, Loupe.Height / 2 - q.Y * scale);
        Canvas.SetLeft(Loupe, p.X - Loupe.Width / 2);
        Canvas.SetTop(Loupe, p.Y - Loupe.Height / 2);
        Loupe.IsVisible = true;
    }
}
