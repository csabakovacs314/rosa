using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Views;

/// <summary>Pointer and keyboard on the figure preview. The model does the work; this only translates gestures.</summary>
public partial class FigurePreviewView : UserControl
{
    private Point? _down;

    /// <summary>Where the press was, relative to the desk (which stays put whatever the page does).</summary>
    private Point? _downOnDesk;
    private string? _item;
    private bool _dragging;

    /// <summary>
    /// Where the map was at the press. Until 0.14.0 the whole picture was slid over the page while dragging and the
    /// map was drawn once at the end: the legend and scale bar slid along, white page showed, and the picture could
    /// be left hanging off the page. Now the map itself is drawn again under the pointer and nothing else moves.
    /// </summary>
    private FigureCanvas.PanStart? _pan;
    private double _dipPerPt = 1;

    public FigurePreviewView()
    {
        InitializeComponent();
        Desk.SizeChanged += (_, _) => Resize();
        // Studio and Study each have a preview of the same figure: only the one on screen may set the size,
        // and it sets it again when it comes back on screen (0.12.1: the page could be bigger than the desk).
        Desk.EffectiveViewportChanged += (_, _) => Resize();
        Picture.PointerPressed += OnPressed;
        Picture.PointerMoved += OnMoved;
        Picture.PointerReleased += OnReleased;
        Picture.PointerCaptureLost += (_, _) => CancelDrag();
        Desk.PointerWheelChanged += OnWheel;
        Desk.KeyDown += OnKey;
        ZoomInButton.Click += (_, _) => Zoom(1.5, null);
        ZoomOutButton.Click += (_, _) => Zoom(1 / 1.5, null);
        FitButton.Click += (_, _) => Fit();
        DataContextChanged += (_, _) =>
        {
            if (Canvas is not null)
            {
                Resize();
            }
        };
    }

    private IFigureCanvas? Canvas => DataContext as IFigureCanvas;

    private void Resize()
    {
        if (Canvas is not { } c || Desk.Bounds.Width < 50 || Desk.Bounds.Height < 50 || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var available = new Size(Math.Max(100, Desk.Bounds.Width - 40), Math.Max(100, Desk.Bounds.Height - 40));
        var scaling = top.RenderScaling;
        if (available == c.Preview.Available && scaling == c.Preview.Scaling && c.Preview.Image != null)
        {
            return;
        }

        c.Preview.Available = available;
        c.Preview.Scaling = scaling;
        c.Preview.Refresh();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Canvas is not { } c || !e.GetCurrentPoint(Picture).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Desk.Focus();
        _down = e.GetPosition(Picture);
        _downOnDesk = e.GetPosition(Desk);
        var pt = c.Preview.ToPt(_down.Value.X, _down.Value.Y);
        _item = FigureCanvas.ItemAt(c, pt);
        _pan = _item == null ? FigureCanvas.BeginPan(c) : null;
        _dipPerPt = c.Preview.DipPerPt;
        _dragging = false;
        e.Pointer.Capture(Picture);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (Canvas is not { } c)
        {
            return;
        }

        var pos = e.GetPosition(Picture);
        if (_downOnDesk is not { } d)
        {
            // show what can be dragged
            var over = FigureCanvas.ItemAt(c, c.Preview.ToPt(pos.X, pos.Y));
            Picture.Cursor = new Cursor(over != null ? StandardCursorType.Hand : StandardCursorType.SizeAll);
            return;
        }

        if (!e.GetCurrentPoint(Picture).Properties.IsLeftButtonPressed)
        {
            CancelDrag(); // the release went elsewhere (another window took the mouse): do not keep following the pointer
            return;
        }

        var delta = e.GetPosition(Desk) - d;
        if (!_dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) < 4)
        {
            return;
        }

        _dragging = true;
        if (_item != null && c.Preview.Layout?.Items.TryGetValue(_item, out var r) == true)
        {
            var k = c.Preview.DipPerPt;
            Ghost.IsVisible = true;
            Ghost.Width = r.Width * k;
            Ghost.Height = r.Height * k;
            Avalonia.Controls.Canvas.SetLeft(Ghost, r.Left * k + delta.X);
            Avalonia.Controls.Canvas.SetTop(Ghost, r.Top * k + delta.Y);
        }
        else if (_pan is { } from)
        {
            FigureCanvas.PanTo(c, from, delta.X / _dipPerPt, delta.Y / _dipPerPt, final: false);
        }
    }

    private void CancelDrag()
    {
        if (_down == null)
        {
            return;
        }

        if (_dragging && _pan is { } from && Canvas is { } c)
        {
            FigureCanvas.CancelPan(c, from);
        }

        _down = null;
        _downOnDesk = null;
        _item = null;
        _pan = null;
        _dragging = false;
        Ghost.IsVisible = false;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (Canvas is not { } c || _down is not { } down || _downOnDesk is not { } d)
        {
            return;
        }

        var delta = e.GetPosition(Desk) - d;
        var pos = down + delta;
        var pan = _pan;
        _down = null;
        _downOnDesk = null;
        _pan = null;
        Ghost.IsVisible = false;
        e.Pointer.Capture(null);
        if (!_dragging)
        {
            c.ClickAt(c.Preview.ToPt(pos.X, pos.Y));
            return;
        }

        if (_item != null)
        {
            var k = c.Preview.DipPerPt;
            var r = c.Preview.Layout!.Items[_item];
            var centre = new Point(r.MidX * k + delta.X, r.MidY * k + delta.Y);
            FigureCanvas.DropItem(c, _item, c.Preview.ToPt(centre.X, centre.Y));
        }
        else if (pan is { } from)
        {
            FigureCanvas.PanTo(c, from, delta.X / _dipPerPt, delta.Y / _dipPerPt, final: true);
        }

        _item = null;
        _dragging = false;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (Canvas is not { } c)
        {
            return;
        }

        var pos = e.GetPosition(Picture);
        Zoom(Math.Pow(1.25, e.Delta.Y), c.Preview.ToPt(pos.X, pos.Y));
        e.Handled = true;
    }

    private void Zoom(double factor, SkiaSharp.SKPoint? at)
    {
        if (Canvas is { } c)
        {
            FigureCanvas.ZoomAt(c, factor, at);
        }
    }

    private void Fit()
    {
        switch (Canvas)
        {
            case FiguresViewModel f:
                f.FitToRecordsCommand.Execute(null);
                break;
            case FigureWizardViewModel w:
                w.FitToRecordsCommand.Execute(null);
                break;
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Canvas is not { } c)
        {
            return;
        }

        const double step = 30;
        switch (e.Key)
        {
            case Key.Left: FigureCanvas.Pan(c, step, 0); break;
            case Key.Right: FigureCanvas.Pan(c, -step, 0); break;
            case Key.Up: FigureCanvas.Pan(c, 0, step); break;
            case Key.Down: FigureCanvas.Pan(c, 0, -step); break;
            case Key.Add or Key.OemPlus: Zoom(1.5, null); break;
            case Key.Subtract or Key.OemMinus: Zoom(1 / 1.5, null); break;
            case Key.D0 or Key.NumPad0: Fit(); break;
            default: return;
        }

        e.Handled = true;
    }
}
