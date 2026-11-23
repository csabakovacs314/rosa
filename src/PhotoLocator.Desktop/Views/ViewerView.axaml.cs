using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PhotoLocator.Desktop.ViewModels;

namespace PhotoLocator.Desktop.Views;

public partial class ViewerView : UserControl
{
    private const double LoupeZoom = 4;

    public ViewerView()
    {
        InitializeComponent();
        Stage.PointerMoved += (_, e) => MoveLoupe(e.GetPosition(Stage));
        Stage.PointerExited += (_, _) => Loupe.IsVisible = false;
        KeyDown += OnKey;
        DataContextChanged += (_, _) =>
        {
            if (Vm is { } vm)
            {
                vm.PropertyChanged += (_, e) =>
                {
                    // a new photo or a turned picture has another shape: fit it again
                    if (e.PropertyName == nameof(MainViewModel.ViewerImage) && vm.ViewerImage is { } bmp && bmp.PixelSize != _lastSize)
                    {
                        _lastSize = bmp.PixelSize;
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => Zoom.ResetMatrix(), Avalonia.Threading.DispatcherPriority.Background);
                    }
                };
            }
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    Zoom.ResetMatrix();
                    Zoom.Focus();
                });
            }
        };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;
    private PixelSize _lastSize;

    private void OnFit(object? sender, RoutedEventArgs e) => Zoom.ResetMatrix();

    private void OnZoomIn(object? sender, RoutedEventArgs e) => Zoom.ZoomIn();

    private void OnZoomOut(object? sender, RoutedEventArgs e) => Zoom.ZoomOut();

    /// <summary>1:1: one picture pixel on one screen pixel.</summary>
    private void OnActual(object? sender, RoutedEventArgs e)
    {
        if (Vm?.ViewerImage is not { } bmp || Picture.Bounds.Width <= 0)
        {
            return;
        }

        Zoom.ResetMatrix();
        var fitScale = Picture.Bounds.Width / bmp.PixelSize.Width;
        var target = 1 / Math.Max(1e-6, fitScale);
        var c = new Point(Stage.Bounds.Width / 2, Stage.Bounds.Height / 2);
        Zoom.ZoomTo(target, c.X, c.Y);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Add or Key.OemPlus:
                Zoom.ZoomIn();
                break;
            case Key.Subtract or Key.OemMinus:
                Zoom.ZoomOut();
                break;
            case Key.D0 or Key.NumPad0:
                Zoom.ResetMatrix();
                break;
            case Key.D1 or Key.NumPad1:
                OnActual(null, new RoutedEventArgs());
                break;
            case Key.R:
                Vm?.RotateViewerCommand.Execute(null);
                break;
            case Key.L:
                if (Vm != null)
                {
                    Vm.LoupeOn = !Vm.LoupeOn;
                }

                break;
            case Key.Left when e.KeyModifiers == KeyModifiers.None:
                Zoom.PanDelta(60, 0);
                break;
            case Key.Right when e.KeyModifiers == KeyModifiers.None:
                Zoom.PanDelta(-60, 0);
                break;
            case Key.Up:
                Zoom.PanDelta(0, 60);
                break;
            case Key.Down:
                Zoom.PanDelta(0, -60);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>The loupe shows the picture under the pointer four times larger than it is on screen now.</summary>
    private void MoveLoupe(Point p)
    {
        if (Vm is not { LoupeOn: true, ViewerImage: not null } || Picture.Bounds.Width <= 0)
        {
            Loupe.IsVisible = false;
            return;
        }

        var inPicture = Stage.TranslatePoint(p, Picture);
        if (inPicture is not { } ip || ip.X < 0 || ip.Y < 0 || ip.X > Picture.Bounds.Width || ip.Y > Picture.Bounds.Height)
        {
            Loupe.IsVisible = false;
            return;
        }

        var scale = Zoom.ZoomX * LoupeZoom;
        LoupeImage.Width = Picture.Bounds.Width * scale;
        LoupeImage.Height = Picture.Bounds.Height * scale;
        Canvas.SetLeft(LoupeImage, Loupe.Width / 2 - ip.X * scale);
        Canvas.SetTop(LoupeImage, Loupe.Height / 2 - ip.Y * scale);
        Canvas.SetLeft(Loupe, p.X - Loupe.Width / 2);
        Canvas.SetTop(Loupe, p.Y - Loupe.Height / 2);
        Loupe.IsVisible = true;
    }
}
