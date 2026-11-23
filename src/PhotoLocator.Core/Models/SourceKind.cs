using System.Text.RegularExpressions;

namespace PhotoLocator.Core.Models;

/// <summary>Where a file most likely came from. A label to help sorting, not a check result.</summary>
public enum SourceKind
{
    Camera = 0,
    ScreenshotOrGraphic = 1,
    MessengerCopy = 2,
    Download = 3,
    Unknown = 4,
}

public static partial class SourceClassifier
{
    public static SourceKind Classify(PhotoRecord p)
    {
        if (p.HasCameraData && !MessengerName(p.FileName))
        {
            return SourceKind.Camera;
        }

        if (p.LooksLikeScreenshotOrGraphic)
        {
            return SourceKind.ScreenshotOrGraphic;
        }

        if (MessengerName(p.FileName))
        {
            return SourceKind.MessengerCopy;
        }

        if (DownloadName(p.FileName))
        {
            return SourceKind.Download;
        }

        // A JPEG without any camera data saved at quality 85 or lower is almost always a re-sent or downloaded copy
        if (!p.HasCameraData && p.Jpeg is { Quality: <= 85 })
        {
            return SourceKind.MessengerCopy;
        }

        return p.HasCameraData ? SourceKind.Camera : SourceKind.Unknown;
    }

    public static string Text(SourceKind k) => k switch
    {
        SourceKind.Camera => "Camera or phone",
        SourceKind.ScreenshotOrGraphic => "Screenshot or graphic",
        SourceKind.MessengerCopy => "Messenger or social media copy",
        SourceKind.Download => "Downloaded from the web",
        _ => "Unknown",
    };

    public static bool MessengerName(string name) => MessengerRegex().IsMatch(name);

    public static bool DownloadName(string name) => DownloadRegex().IsMatch(name);

    // WhatsApp (IMG-20240101-WA0001, WhatsApp Image ...), Telegram (photo_2024-01-01_12-00-00), Messenger (received_123),
    // Facebook (FB_IMG_123, 123_456_789_n.jpg), Signal (signal-2024-...), Viber (viber_image_...), Instagram (IMG_xxxx from insta)
    [GeneratedRegex(@"(^IMG-\d{8}-WA\d+)|(^VID-\d{8}-WA\d+)|(WhatsApp (Image|Bild|Imagem))|(^photo_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2})|(^received_\d+)|(^FB_IMG_\d+)|(^\d{6,}_\d{6,}_\d{6,}_[nob]\.)|(^signal-\d{4}-)|(^viber_image)|(^Messenger_creation)",
        RegexOptions.IgnoreCase)]
    private static partial Regex MessengerRegex();

    [GeneratedRegex(@"(^download(\s*\(\d+\))?\.)|(^images?(\s*\(\d+\))?\.)|(^unnamed(\s*\(\d+\))?\.)|(^image(\s*\(\d+\))?\.)|(^pexels-)|(^unsplash)|(^pngtree)|(^istockphoto-)|(^shutterstock_)",
        RegexOptions.IgnoreCase)]
    private static partial Regex DownloadRegex();
}
