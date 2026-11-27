using System.Runtime.InteropServices;
using Rosa.Core.Field;

namespace Rosa.Desktop.Services;

/// <summary>0.15.0: the Downloads folder (where a browser saves a zip from drive.google.com) and the drives of this PC.</summary>
public static class KnownFolders
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>For tests: a folder that stands in for Downloads.</summary>
    public static string? DownloadsOverride { get; set; }

    /// <summary>For tests: the drives and home folder the source dialog looks at.</summary>
    public static Func<IEnumerable<DriveEntry>>? DrivesOverride { get; set; }

    public static string? HomeOverride { get; set; }

    public static string Home => HomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string Downloads
    {
        get
        {
            if (DownloadsOverride is { } o)
            {
                return o;
            }

            if (OperatingSystem.IsWindows())
            {
                try
                {
                    if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out var ptr) == 0)
                    {
                        try
                        {
                            if (Marshal.PtrToStringUni(ptr) is { Length: > 0 } path)
                            {
                                return path;
                            }
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(ptr);
                        }
                    }
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    // fall back to the usual place
                }
            }

            return Path.Combine(Home, "Downloads");
        }
    }

    /// <summary>The ready drives: their root, label and whether they are removable (SD card, USB stick, camera).</summary>
    public static IEnumerable<DriveEntry> Drives()
    {
        if (DrivesOverride is { } o)
        {
            return o();
        }

        var list = new List<DriveEntry>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is DriveType.CDRom or DriveType.Ram or DriveType.NoRootDirectory or DriveType.Unknown)
                {
                    continue;
                }

                // a Linux test machine lists /proc, /sys and friends: only real roots are of interest
                if (!OperatingSystem.IsWindows() && d.RootDirectory.FullName != "/" && !d.RootDirectory.FullName.StartsWith("/media", StringComparison.Ordinal) &&
                    !d.RootDirectory.FullName.StartsWith("/mnt", StringComparison.Ordinal))
                {
                    continue;
                }

                list.Add(new DriveEntry(d.RootDirectory.FullName, d.VolumeLabel ?? "", d.DriveType == DriveType.Removable));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a drive that is not ready (an empty card reader) is left out
            }
        }

        return list;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}
