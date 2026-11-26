using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Rosa.Core.Figures;
using SkiaSharp;

namespace Rosa.Desktop.Figures;

/// <summary>
/// Draws the preview of a figure in the background, newest request wins, and fetches the map tiles it lacks,
/// then draws again. The preview is the export, smaller: what you see is what goes into the document.
/// </summary>
public sealed partial class PreviewEngine : ObservableObject
{
    private readonly Func<FigureInput?> _input;
    private int _version;
    private CancellationTokenSource? _tilesCts;
    private bool _rendering;
    private bool _again;

    /// <summary>A drawing is in progress or waiting (tests wait for this to clear).</summary>
    public bool Busy => _rendering || _again;

    public PreviewEngine(Func<FigureInput?> input) => _input = input;

    [ObservableProperty]
    private Bitmap? _image;

    [ObservableProperty]
    private string _status = "";

    /// <summary>Pixels per point of the last drawing (the view divides by it to find points under the pointer).</summary>
    public float PxPerPt { get; private set; } = 1;

    public FigureLayout? Layout { get; private set; }

    /// <summary>Room for the preview in device-independent pixels (set by the view).</summary>
    public Size Available { get; set; } = new(900, 620);

    /// <summary>Screen scaling (1.5 on a 150 % screen): the bitmap is drawn at physical pixels so it stays sharp.</summary>
    public double Scaling { get; set; } = 1;

    public event Action? Drawn;

    /// <summary>For tests: draw on this thread.</summary>
    public static bool Synchronous { get; set; }

    public void Refresh()
    {
        var input = _input();
        if (input == null)
        {
            Image = null;
            Layout = null;
            Status = "";
            _again = false;
            return;
        }

        var (w, h) = FigureRenderer.PageSize(input.Spec);
        var px = (float)Math.Clamp(Math.Min(Available.Width / w, Available.Height / h) * Scaling, 0.3, 8);
        if (Synchronous)
        {
            Apply(Render(input, px), Interlocked.Increment(ref _version), input);
            return;
        }

        if (_rendering)
        {
            // one drawing at a time: while the map is dragged a request comes with every mouse move, and the
            // drawing in progress is shown before the newest state is drawn (0.14.1: the map follows the pointer)
            _again = true;
            return;
        }

        _rendering = true;
        var v = Interlocked.Increment(ref _version);
        _ = Task.Run(() => Render(input, px)).ContinueWith(t =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                _rendering = false;
                if (t.IsCompletedSuccessfully)
                {
                    Apply(t.Result, v, input);
                }
                else
                {
                    Status = "The preview could not be drawn: " + t.Exception?.GetBaseException().Message;
                }

                if (_again)
                {
                    _again = false;
                    Refresh();
                }
            });
        }, TaskScheduler.Default);
    }

    private static (byte[] Pixels, int W, int H, FigureLayout Layout, float Px) Render(FigureInput input, float px)
    {
        var (bmp, layout) = FigureRenderer.Raster(input, px);
        using (bmp)
        {
            return (bmp.Bytes, bmp.Width, bmp.Height, layout, px);
        }
    }

    private void Apply((byte[] Pixels, int W, int H, FigureLayout Layout, float Px) r, int version, FigureInput input)
    {
        if (version != _version)
        {
            return;
        }

        var handle = System.Runtime.InteropServices.GCHandle.Alloc(r.Pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            Image = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, handle.AddrOfPinnedObject(), new PixelSize(r.W, r.H), new Vector(96 * Scaling, 96 * Scaling), r.W * 4);
        }
        finally
        {
            handle.Free();
        }

        PxPerPt = r.Px;
        Layout = r.Layout;
        Status = r.Layout.MissingTiles > 0 ? $"Loading the map: {r.Layout.MissingTiles} of {r.Layout.Tiles.Count} pieces still to come..." : "";
        Drawn?.Invoke();
        if (r.Layout.MissingTiles > 0 && input.Spec.BaseMap is not (BaseMapKind.Plain or BaseMapKind.None))
        {
            _ = FetchTiles(input.Spec.BaseMap, r.Layout.Tiles.ToList(), version);
        }
    }

    private async Task FetchTiles(BaseMapKind kind, List<(int Z, int X, int Y)> tiles, int version)
    {
        _tilesCts?.Cancel();
        var cts = _tilesCts = new CancellationTokenSource();
        var failed = await TileFetcher.Shared.EnsureAsync(kind, tiles, null, cts.Token).ConfigureAwait(false);
        if (cts.IsCancellationRequested)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (version != _version)
            {
                return;
            }

            if (failed > 0 && failed == tiles.Count)
            {
                Status = TileFetcher.Shared.Offline
                    ? "Map pieces are not downloaded in offline mode. Plain works without internet."
                    : "The map could not be downloaded (no internet?). Plain works without internet.";
                return;
            }

            Refresh();
        });
    }

    /// <summary>Waits until every tile of the current figure is here (exports call this first).</summary>
    public static async Task<int> EnsureTilesAsync(FigureInput input, CancellationToken ct = default)
    {
        if (input.Spec.BaseMap is BaseMapKind.Plain or BaseMapKind.None)
        {
            return 0;
        }

        var (bmp, layout) = FigureRenderer.Raster(input, 0.1f);
        bmp.Dispose();
        return await TileFetcher.Shared.EnsureAsync(input.Spec.BaseMap, layout.Tiles.ToList(), null, ct).ConfigureAwait(false);
    }

    /// <summary>Converts a point under the pointer (device-independent pixels of the image) into figure points.</summary>
    public SKPoint ToPt(double x, double y) => new((float)(x * Scaling / PxPerPt), (float)(y * Scaling / PxPerPt));

    /// <summary>Device-independent pixels per figure point, as shown.</summary>
    public double DipPerPt => PxPerPt / Scaling;
}
