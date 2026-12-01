namespace Rosa.Desktop.Services;

/// <summary>
/// 0.16.4: files ROSA deletes on the user's behalf (copies of a deleted field day) go to the Windows Recycle Bin, so a
/// mistake can be undone there. Elsewhere (tests on Linux) they are deleted.
/// </summary>
public static class RecycleBin
{
    /// <summary>For tests: receives each file instead.</summary>
    public static Action<string>? Override { get; set; }

    /// <summary>Sends the files to the Recycle Bin; returns those that could not be moved (in use).</summary>
    public static List<string> Send(IEnumerable<string> files)
    {
        var left = new List<string>();
        foreach (var f in files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (Override is { } o)
                {
                    o(f);
                }
                else if (OperatingSystem.IsWindows())
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                else
                {
                    File.Delete(f);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                left.Add(f);
            }
        }

        return left;
    }

    /// <summary>Removes a folder ROSA made when nothing is left in it.</summary>
    public static void RemoveIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // stays
        }
    }
}
