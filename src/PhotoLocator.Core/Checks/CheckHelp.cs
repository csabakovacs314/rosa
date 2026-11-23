namespace PhotoLocator.Core.Checks;

/// <summary>"What does this mean?" for every check (rule T3, Nielsen H10). Plain language, with the limits.</summary>
public static class CheckHelp
{
    public static readonly IReadOnlyDictionary<string, string> Text = new Dictionary<string, string>
    {
        ["A01"] = "Cameras and phones write their own name into the file. Image editors such as Photoshop, GIMP or Snapseed " +
                  "replace it with theirs when they save. A failed result means an editor saved this file. Raw developers " +
                  "(Lightroom, Capture One) only warn, because developing a raw photo is normal. Someone can rewrite this tag, so a pass proves nothing.",
        ["A02"] = "Cameras write when the photo was taken and when the file was last changed. Both are normally the same. " +
                  "A change days later means the file was saved again, often by an editor. A small difference of a few minutes " +
                  "can come from the phone itself. A change date before the capture date usually means a wrong camera clock.",
        ["A03"] = "Phones write the GPS satellite time (always UTC) and their own clock time. After allowing for the time zone " +
                  "they should agree within a minute or two. A large difference that is not a time zone step can mean the location " +
                  "was added or changed later. A GPS fix can also be old (the phone had no signal), which gives a warning, not a failure.",
        ["A04"] = "Most cameras store a small preview picture inside the file. Many editors change the photo but leave the old " +
                  "preview. If the preview shows different content, or a different shape, the photo was changed after it was taken. " +
                  "Some phones make slightly different previews, so small differences only warn.",
        ["A05"] = "JPEG compression leaves a fingerprint: the quantization tables and the quality. Phones and cameras save at " +
                  "quality 90 or higher. A camera photo saved at a lower quality was most likely saved again by an app or a " +
                  "messaging service. Photoshop also leaves its own markers. This check only warns.",
        ["A06"] = "Saving a JPEG twice leaves traces of the first save. The app saves a part of the photo again at many qualities " +
                  "and looks for a dip at a quality lower than the file's own: that dip is where it was saved before. " +
                  "Typical for photos that went through a messenger and were then saved again. Flat areas are left out. Warns only.",
        ["A07"] = "Every JPEG is built from 8 x 8 pixel blocks. A part pasted in from another photo usually brings its own block " +
                  "grid, shifted against the photo's grid. The app looks for an area where the grid is shifted. Regular patterns " +
                  "(tiles, fences, text) can cause it too, so it only warns. Use the error level view to look for yourself.",
        ["A08"] = "Cameras write the size of the image they took. If the image is now smaller with the same shape, it was resized " +
                  "(apps and online services do this). If the shape is different, it was cropped.",
        ["A09"] = "Without a camera make, model or capture date there is nothing to check. Messaging apps, social media and " +
                  "screenshots remove or never have this data. It does not mean the picture was edited.",
        ["A10"] = "Adobe software and some others keep an edit history (XMP) inside the file: which program saved it and when. " +
                  "An entry from an image editor means the file was edited. Most files have no history; that proves nothing.",
        ["A11"] = "Content Credentials (C2PA) are a signed record of where a picture came from and how it was changed, written by " +
                  "some newer cameras, phones and editors. The app checks the signature with the official C2PA library and trust list. " +
                  "Verified means a known signer signed it and the file has not changed since. A signature from a signer that is not " +
                  "on the trust list only warns: anyone can make one. A broken signature fails: the file was changed after signing.",
        ["A12"] = "Image generators and some editors mark AI-made pictures (IPTC Digital Source Type, or in Content Credentials). " +
                  "A marker means the file says it was made or changed by AI. Most AI pictures carry no marker, so no marker proves nothing.",
        ["A13"] = "A clone stamp or copy and paste repeats one part of the picture somewhere else, for example to hide an object. " +
                  "The app compares every small square of the picture with all others and looks for many squares that repeat " +
                  "with the same shift. Flat areas such as sky are left out. Repeating things (windows, tiles, a fence, text) " +
                  "can also match, so it only warns: the Clone view shows both areas.",
        ["A14"] = "Every camera saves its photos in a few sizes and with its own JPEG compression tables. The app learns these from " +
                  "the other untouched photos of the same camera model in your library, and warns when a photo does not fit: " +
                  "usually it was cropped, straightened or saved again by an app. It needs at least three other photos from the same model, " +
                  "and gets better when you mark photos as original or edited.",
    };

    public static string For(string checkId) => Text.TryGetValue(checkId, out var t) ? t : "";
}
