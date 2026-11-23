using ImageMagick;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// Reads text in pictures with the OCR engine built into Windows 10 and 11 (Windows.Media.Ocr), on this PC.
/// Uses the user's Windows display languages. Not available on other systems (returns null there).
/// </summary>
public static class OcrService
{
#if WINDOWS
    private static readonly Lazy<global::Windows.Media.Ocr.OcrEngine?> Engine = new(() =>
        global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages());

    public static bool IsAvailable
    {
        get
        {
            try
            {
                return Engine.Value != null;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static string LanguageText => IsAvailable ? Engine.Value!.RecognizerLanguage.DisplayName : "not available";

    /// <summary>The text found, or "" when there is none. Null when the picture cannot be read.</summary>
    public static async Task<string?> ReadAsync(string path)
    {
        if (!IsAvailable)
        {
            return null;
        }

        byte[] bmp;
        using (var image = ThumbnailRenderer.Open(path, 0))
        {
            if (image == null)
            {
                return null;
            }

            var max = (uint)global::Windows.Media.Ocr.OcrEngine.MaxImageDimension;
            if (image.Width > max || image.Height > max)
            {
                image.Resize(new MagickGeometry(max, max));
            }

            image.ColorSpace = ColorSpace.sRGB;
            bmp = image.ToByteArray(MagickFormat.Bmp);
        }

        using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new global::Windows.Storage.Streams.DataWriter(stream))
        {
            writer.WriteBytes(bmp);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var result = await Engine.Value!.RecognizeAsync(bitmap);
        return string.Join("\n", result.Lines.Select(l => l.Text)).Trim();
    }
#else
    public static bool IsAvailable => false;

    public static string LanguageText => "only on Windows";

    public static Task<string?> ReadAsync(string path) => Task.FromResult<string?>(null);
#endif
}
