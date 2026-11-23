using System.Collections.Concurrent;
using PhotoLocator.Core.Figures;
using PhotoLocator.Desktop.Map;
using SkiaSharp;

namespace PhotoLocator.Desktop.Figures;

/// <summary>
/// Map tiles for figures: from the disk cache, else downloaded (two at a time, with a clear User-Agent, as the
/// OpenStreetMap tile policy asks). The renderer only uses what is already here; the view draws again when more arrive.
/// </summary>
public sealed class TileFetcher
{
    public static TileFetcher Shared { get; } = new();

    private static readonly HttpClient Http = CreateClient();
    private readonly SemaphoreSlim _gate = new(2);
    private readonly ConcurrentDictionary<string, SKImage> _memory = new();
    private readonly ConcurrentDictionary<string, Task> _pending = new();
    private readonly ConcurrentDictionary<string, DateTime> _failed = new();

    /// <summary>For tests and offline use: no downloads, cache only.</summary>
    public bool Offline { get; set; }

    private static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", MapController.UserAgent);
        return h;
    }

    public static int MaxZoom(BaseMapKind kind) => kind switch
    {
        BaseMapKind.Terrain => 17,
        BaseMapKind.Satellite => 15,
        _ => 19,
    };

    public static string Credit(BaseMapKind kind) => kind switch
    {
        BaseMapKind.Plain => "Base map: Natural Earth (public domain).",
        BaseMapKind.LightStreet or BaseMapKind.Street => "Base map © OpenStreetMap contributors (ODbL).",
        BaseMapKind.Terrain => "Base map © OpenStreetMap contributors, SRTM; style © OpenTopoMap (CC BY-SA).",
        BaseMapKind.Satellite => "Sentinel-2 cloudless 2020 by EOX IT Services (CC BY-NC-SA 4.0), contains modified Copernicus Sentinel data.",
        _ => "",
    };

    /// <summary>The short credit printed on the map itself.</summary>
    public static string MapCredit(BaseMapKind kind) => kind switch
    {
        BaseMapKind.LightStreet or BaseMapKind.Street => "© OpenStreetMap contributors",
        BaseMapKind.Terrain => "© OpenStreetMap contributors, © OpenTopoMap",
        BaseMapKind.Satellite => "Sentinel-2 cloudless by EOX",
        _ => "",
    };

    private static string Url(BaseMapKind kind, int z, int x, int y) => kind switch
    {
        BaseMapKind.Terrain => $"https://{"abc"[(x + y) % 3]}.tile.opentopomap.org/{z}/{x}/{y}.png",
        BaseMapKind.Satellite => $"https://tiles.maps.eox.at/wmts/1.0.0/s2cloudless-2020_3857/default/g/{z}/{y}/{x}.jpg",
        _ => $"https://tile.openstreetmap.org/{z}/{x}/{y}.png",
    };

    private static string FilePath(BaseMapKind kind, int z, int x, int y)
    {
        var name = kind switch
        {
            BaseMapKind.Terrain => "fig-topo",
            BaseMapKind.Satellite => "fig-s2",
            _ => "fig-osm",
        };
        var ext = kind == BaseMapKind.Satellite ? "jpg" : "png";
        return Path.Combine(AppPaths.TileCacheFolder, name, z.ToString(System.Globalization.CultureInfo.InvariantCulture),
            x.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{y}.{ext}");
    }

    private static string Key(BaseMapKind kind, int z, int x, int y) => $"{(kind == BaseMapKind.LightStreet ? BaseMapKind.Street : kind)}/{z}/{x}/{y}";

    /// <summary>A tile if it is in memory or on disk, else null.</summary>
    public SKImage? Get(BaseMapKind kind, int z, int x, int y)
    {
        var key = Key(kind, z, x, y);
        if (_memory.TryGetValue(key, out var img))
        {
            return img;
        }

        var path = FilePath(kind, z, x, y);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            img = SKImage.FromEncodedData(File.ReadAllBytes(path));
            if (img != null)
            {
                if (_memory.Count > 600)
                {
                    _memory.Clear();
                }

                _memory[key] = img;
            }

            return img;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Downloads the tiles that are not here yet. Returns how many could not be had.</summary>
    public async Task<int> EnsureAsync(BaseMapKind kind, IReadOnlyCollection<(int Z, int X, int Y)> tiles, IProgress<int>? done = null, CancellationToken ct = default)
    {
        var missing = tiles.Where(t => Get(kind, t.Z, t.X, t.Y) == null).ToList();
        if (missing.Count == 0 || Offline)
        {
            return Offline ? missing.Count : 0;
        }

        var count = 0;
        var failed = 0;
        await Task.WhenAll(missing.Select(async t =>
        {
            var key = Key(kind, t.Z, t.X, t.Y);
            if (_failed.TryGetValue(key, out var when) && DateTime.UtcNow - when < TimeSpan.FromMinutes(2))
            {
                Interlocked.Increment(ref failed);
                return;
            }

            var task = _pending.GetOrAdd(key, _ => Download(kind, t.Z, t.X, t.Y, key, ct));
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                _failed[key] = DateTime.UtcNow;
                Interlocked.Increment(ref failed);
            }
            finally
            {
                _pending.TryRemove(key, out _);
                done?.Report(Interlocked.Increment(ref count));
            }
        })).ConfigureAwait(false);
        return failed;
    }

    private async Task Download(BaseMapKind kind, int z, int x, int y, string key, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var bytes = await Http.GetByteArrayAsync(Url(kind, z, x, y), ct).ConfigureAwait(false);
            var path = FilePath(kind, z, x, y);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
            if (SKImage.FromEncodedData(bytes) is { } img)
            {
                _memory[key] = img;
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
