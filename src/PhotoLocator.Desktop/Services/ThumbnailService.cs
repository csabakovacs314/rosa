using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using ImageMagick;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// Makes small JPEG copies of photos for the list and the details pane.
/// Copies are cached on disk by SHA-256, so each photo is decoded once. Originals are only read.
/// </summary>
public static class ThumbnailRenderer
{
    private static readonly Dictionary<string, MagickFormat> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = MagickFormat.Jpeg, [".jpeg"] = MagickFormat.Jpeg, [".jpe"] = MagickFormat.Jpeg,
        [".heic"] = MagickFormat.Heic, [".heif"] = MagickFormat.Heif,
        [".png"] = MagickFormat.Png, [".webp"] = MagickFormat.WebP,
        [".tif"] = MagickFormat.Tiff, [".tiff"] = MagickFormat.Tiff,
        [".dng"] = MagickFormat.Dng, [".cr2"] = MagickFormat.Cr2, [".cr3"] = MagickFormat.Cr3,
        [".nef"] = MagickFormat.Nef, [".arw"] = MagickFormat.Arw, [".orf"] = MagickFormat.Orf,
        [".rw2"] = MagickFormat.Rw2, [".raf"] = MagickFormat.Raf, [".pef"] = MagickFormat.Pef,
        [".srw"] = MagickFormat.Srw,
    };

    static ThumbnailRenderer()
    {
        // Untrusted files: cap what one image may use, and never let ImageMagick guess the format
        // from the content (each file is read with the decoder for its extension only).
        ResourceLimits.Width = 40_000;
        ResourceLimits.Height = 40_000;
        ResourceLimits.Area = 400_000_000;
        ResourceLimits.Memory = 1_500_000_000;
    }

    public static bool CanRender(string path) => Formats.ContainsKey(Path.GetExtension(path));

    /// <summary>Opens a photo with the decoder for its extension, decoded at about <paramref name="decodeSize"/> pixels when the format allows it.</summary>
    internal static MagickImage? Open(string sourcePath, int decodeSize)
    {
        if (!Formats.TryGetValue(Path.GetExtension(sourcePath), out var format))
        {
            return null;
        }

        var settings = new MagickReadSettings { Format = format };
        if (format == MagickFormat.Jpeg && decodeSize > 0)
        {
            settings.SetDefine(MagickFormat.Jpeg, "size", $"{decodeSize}x{decodeSize}");
        }

        var image = new MagickImage(sourcePath, settings);
        image.AutoOrient();
        return image;
    }

    internal static MagickFormat? FormatOf(string path) => Formats.TryGetValue(Path.GetExtension(path), out var f) ? f : null;

    /// <summary>Writes a JPEG no larger than size x size, rotated as the camera intended. Returns an error text or null.</summary>
    public static string? Render(string sourcePath, string destPath, int size)
    {
        if (!Formats.TryGetValue(Path.GetExtension(sourcePath), out var format))
        {
            return "No preview for this file type.";
        }

        try
        {
            var settings = new MagickReadSettings { Format = format };
            if (format == MagickFormat.Jpeg)
            {
                // Lets libjpeg decode at a reduced scale: much faster for big photos.
                settings.SetDefine(MagickFormat.Jpeg, "size", $"{size * 2}x{size * 2}");
            }

            using var image = new MagickImage(sourcePath, settings);
            image.AutoOrient();
            image.Thumbnail(new MagickGeometry((uint)size, (uint)size));
            image.Strip();
            image.Quality = 82;
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            var tmp = destPath + ".tmp";
            image.Write(tmp, MagickFormat.Jpeg);
            File.Move(tmp, destPath, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}

/// <summary>Disk cache plus a small in-memory cache of decoded bitmaps, with limited parallel work.</summary>
public sealed class ThumbnailService
{
    public const int ThumbSize = 160;
    public const int PreviewSize = 1024;

    private readonly string _cacheDir;
    private readonly SemaphoreSlim _gate = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

    /// <summary>Inspector maps are asked for by the person: they do not wait behind a grid full of thumbnails.</summary>
    private readonly SemaphoreSlim _mapGate = new(2);
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inflight = new();
    private readonly ConcurrentDictionary<string, string> _failed = new();
    private readonly object _lruLock = new();
    private readonly LinkedList<(string Key, Bitmap Bitmap)> _lru = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap)>> _index = new();
    private readonly int _capacity;

    public ThumbnailService(string cacheDir, int capacity = 400)
    {
        _cacheDir = cacheDir;
        _capacity = capacity;
    }

    private static ThumbnailService? _shared;

    public static ThumbnailService Shared
    {
        get => _shared ??= new ThumbnailService(Path.Combine(AppPaths.DataFolder, "thumbs"));
        set => _shared = value;
    }

    private static string Key(string sha256, int size) => $"{sha256}_{size}";

    public string CachePath(string sha256, int size) =>
        Path.Combine(_cacheDir, sha256.Length >= 2 ? sha256[..2] : "00", $"{Key(sha256, size)}.jpg");

    public bool HasFailed(string sha256, int size) => _failed.ContainsKey(Key(sha256, size));

    public string? FailureReason(string sha256, int size) => _failed.TryGetValue(Key(sha256, size), out var r) ? r : null;

    public Bitmap? TryGetCached(string sha256, int size)
    {
        lock (_lruLock)
        {
            if (_index.TryGetValue(Key(sha256, size), out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Bitmap;
            }
        }

        return null;
    }

    /// <summary>Returns the bitmap, making the cached copy first if needed. Null if the file has no preview.</summary>
    public Task<Bitmap?> GetAsync(string sha256, string sourcePath, int size)
    {
        if (TryGetCached(sha256, size) is { } hit)
        {
            return Task.FromResult<Bitmap?>(hit);
        }

        var key = Key(sha256, size);
        if (_failed.ContainsKey(key))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        return _inflight.GetOrAdd(key, _ => Task.Run(async () =>
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var file = CachePath(sha256, size);
                if (!File.Exists(file))
                {
                    if (!File.Exists(sourcePath))
                    {
                        _failed[key] = "The original file is no longer there.";
                        return null;
                    }

                    if (ThumbnailRenderer.Render(sourcePath, file, size) is { } error)
                    {
                        _failed[key] = error;
                        return null;
                    }
                }

                var bmp = new Bitmap(file);
                Remember(key, bmp);
                return bmp;
            }
            catch (Exception ex)
            {
                _failed[key] = ex.Message;
                return null;
            }
            finally
            {
                _gate.Release();
                _inflight.TryRemove(key, out Task<Bitmap?>? _);
            }
        }));
    }

    /// <summary>
    /// A cached image made by <paramref name="produce"/> (error level image, embedded preview, ...).
    /// produce writes the file at the given path and returns null, or returns why it could not.
    /// </summary>
    public Task<Bitmap?> GetGeneratedAsync(string sha256, string kind, Func<string, string?> produce)
    {
        var key = $"{sha256}_{kind}";
        lock (_lruLock)
        {
            if (_index.TryGetValue(key, out var node))
            {
                return Task.FromResult<Bitmap?>(node.Value.Bitmap);
            }
        }

        if (_failed.ContainsKey(key))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        return _inflight.GetOrAdd(key, _ => Task.Run(async () =>
        {
            await _mapGate.WaitAsync().ConfigureAwait(false);
            try
            {
                var file = Path.Combine(_cacheDir, sha256.Length >= 2 ? sha256[..2] : "00", key + ".jpg");
                // the shard folder may not exist yet: a map can be asked for before any thumbnail of the photo
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (!File.Exists(file) && produce(file) is { } error)
                {
                    _failed[key] = error;
                    return null;
                }

                var bmp = new Bitmap(file);
                Remember(key, bmp);
                return bmp;
            }
            catch (Exception ex)
            {
                _failed[key] = ex.Message;
                return null;
            }
            finally
            {
                _mapGate.Release();
                _inflight.TryRemove(key, out Task<Bitmap?>? _);
            }
        }));
    }

    public Bitmap? TryGetGenerated(string sha256, string kind)
    {
        lock (_lruLock)
        {
            return _index.TryGetValue($"{sha256}_{kind}", out var node) ? node.Value.Bitmap : null;
        }
    }

    public string? GeneratedFailure(string sha256, string kind) =>
        _failed.TryGetValue($"{sha256}_{kind}", out var r) ? r : null;

    private void Remember(string key, Bitmap bmp)
    {
        lock (_lruLock)
        {
            if (_index.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
            }

            _index[key] = _lru.AddFirst((key, bmp));
            while (_lru.Count > _capacity)
            {
                // Not disposed here: the bitmap may still be on screen. The GC frees it once unused.
                var last = _lru.Last!;
                _lru.RemoveLast();
                _index.Remove(last.Value.Key);
            }
        }
    }
}
