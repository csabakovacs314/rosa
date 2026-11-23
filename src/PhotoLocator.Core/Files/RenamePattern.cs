using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Files;

public sealed record RenamePlan(PhotoRecord Photo, string OldPath, string NewPath)
{
    public bool Changes => !string.Equals(OldPath, NewPath, StringComparison.Ordinal);
}

/// <summary>
/// New file names from metadata, like the geotagging tools do: {date}, {time}, {date:yyyyMMdd}, {place},
/// {town}, {country}, {camera}, {name} (old name), {counter} or {counter:3}. Never two files with one name.
/// </summary>
public static partial class RenamePattern
{
    public const string Default = "{date}_{time}_{town}";

    public static string Apply(string pattern, PhotoRecord p, int counter)
    {
        var inv = CultureInfo.InvariantCulture;
        var taken = p.TakenLocal;
        var town = p.Place is { } pl ? (pl.Contains(" from ", StringComparison.Ordinal) ? pl[(pl.IndexOf(" from ", StringComparison.Ordinal) + 6)..] : pl).Split(',')[0].Trim() : "";
        var result = TokenRegex().Replace(pattern, m =>
        {
            var key = m.Groups[1].Value.ToLowerInvariant();
            var fmt = m.Groups[2].Success ? m.Groups[2].Value : null;
            return key switch
            {
                "date" => taken?.ToString(fmt ?? "yyyy-MM-dd", inv) ?? "no-date",
                "time" => taken?.ToString(fmt ?? "HHmmss", inv) ?? "",
                "place" => p.Place ?? "",
                "town" => town,
                "country" => p.CountryCode ?? "",
                "camera" => string.Join(" ", new[] { p.CameraMake, p.CameraModel }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()),
                "name" => Path.GetFileNameWithoutExtension(p.FileName),
                "counter" => counter.ToString(new string('0', int.TryParse(fmt, out var w) ? Math.Clamp(w, 1, 6) : 3), inv),
                _ => m.Value,
            };
        });
        return Clean(result);
    }

    /// <summary>Removes characters Windows does not allow and tidies separators left by empty fields.</summary>
    public static string Clean(string name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var sb = new StringBuilder();
        foreach (var ch in name)
        {
            sb.Append(bad.Contains(ch) || char.IsControl(ch) ? '_' : ch);
        }

        var s = MultiSep().Replace(sb.ToString(), m => m.Value[0].ToString()).Trim(' ', '_', '-', '.');
        return s.Length == 0 ? "photo" : s.Length > 150 ? s[..150] : s;
    }

    /// <summary>Plans new paths in the same folders (or in <paramref name="targetFolder"/>), resolving clashes with " (2)".</summary>
    public static List<RenamePlan> Plan(IReadOnlyList<PhotoRecord> photos, string pattern, string? targetFolder = null)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moving = photos.Select(p => p.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var plans = new List<RenamePlan>();
        var counter = 1;
        foreach (var p in photos.OrderBy(p => p.TakenLocal ?? DateTime.MaxValue).ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var folder = targetFolder ?? Path.GetDirectoryName(p.FilePath) ?? "";
            var ext = Path.GetExtension(p.FileName).ToLowerInvariant();
            var stem = Apply(pattern, p, counter++);
            var path = Path.Combine(folder, stem + ext);
            for (var i = 2; taken.Contains(path) || (File.Exists(path) && !moving.Contains(path) && !string.Equals(path, p.FilePath, StringComparison.OrdinalIgnoreCase)); i++)
            {
                path = Path.Combine(folder, $"{stem} ({i}){ext}");
            }

            taken.Add(path);
            plans.Add(new RenamePlan(p, p.FilePath, path));
        }

        return plans;
    }

    [GeneratedRegex(@"\{(date|time|place|town|country|camera|name|counter)(?::([^}]+))?\}", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"([_\- ])[_\- ]+")]
    private static partial Regex MultiSep();
}
