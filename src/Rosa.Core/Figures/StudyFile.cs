using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rosa.Core.Storage;

namespace Rosa.Core.Figures;

/// <summary>
/// A study to send to a colleague: one ".rosastudy" file (a zip) with the records, symbols and figures as JSON,
/// and small pictures of the photo records. The colleague opens it in Rosa and gets the same figures.
/// </summary>
public static class StudyFile
{
    public const string Extension = ".rosastudy";

    /// <summary>Study files from Photo Location Identifier 0.9.x; they open the same way.</summary>
    public const string LegacyExtension = ".plstudy";

    private sealed class Content
    {
        public int Version { get; set; } = 1;
        public string Name { get; set; } = "";
        public string? Notes { get; set; }
        public List<GroupStyle> Groups { get; set; } = new();
        public List<StudyRecord> Records { get; set; } = new();
        public List<FigureOut> Figures { get; set; } = new();
    }

    private sealed class FigureOut
    {
        public string Name { get; set; } = "";
        public int Sort { get; set; }
        public string Spec { get; set; } = "{}";
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Writes the study. records are the resolved ones (with the photos' current positions). thumbnail(photoId) gives a small JPEG or null.</summary>
    public static void Write(string path, Study study, IReadOnlyList<GroupStyle> groups, IReadOnlyList<StudyRecord> records,
        IReadOnlyList<Figure> figures, Func<long, byte[]?>? thumbnail = null)
    {
        var content = new Content
        {
            Name = study.Name,
            Notes = study.Notes,
            Groups = groups.ToList(),
            Records = records.Select(r => new StudyRecord
            {
                Group = r.Group, Latitude = r.Latitude, Longitude = r.Longitude, Date = r.Date, Note = r.Note, Source = r.Source,
                OriginalPosition = r.OriginalPosition, UncertaintyM = r.UncertaintyM, Visible = r.Visible,
                Recorder = r.Recorder, Determiner = r.Determiner, Abundance = r.Abundance, Habitat = r.Habitat, Status = r.Status,
                Qualifier = r.Qualifier, IdRemarks = r.IdRemarks,
                // the colleague does not have the photo: keep a note of which one it was
                PhotoId = r.PhotoId,
            }).ToList(),
            Figures = figures.Select(f => new FigureOut { Name = f.Name, Sort = f.Sort, Spec = f.Spec.ToJson() }).ToList(),
        };
        var tmp = path + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("study.json").Open()))
            {
                w.Write(JsonSerializer.Serialize(content, Json));
            }

            if (thumbnail != null)
            {
                foreach (var id in records.Where(r => r.PhotoId != null).Select(r => r.PhotoId!.Value).Distinct())
                {
                    if (thumbnail(id) is { } jpg)
                    {
                        using var s = zip.CreateEntry($"photos/{id}.jpg", CompressionLevel.NoCompression).Open();
                        s.Write(jpg);
                    }
                }
            }
        }

        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Reads a study file into this library as a new study. Photo records become points (the photos stay with the sender).</summary>
    public static Study Import(string path, PhotoRepository repo)
    {
        Content content;
        using (var zip = ZipFile.OpenRead(path))
        {
            var entry = zip.GetEntry("study.json") ?? throw new InvalidDataException("This is not a ROSA study file.");
            using var r = new StreamReader(entry.Open());
            content = JsonSerializer.Deserialize<Content>(r.ReadToEnd(), Json) ?? throw new InvalidDataException("The study file is empty.");
        }

        var names = repo.GetStudies().Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = content.Name;
        for (var i = 2; names.Contains(name); i++)
        {
            name = $"{content.Name} ({i})";
        }

        var study = repo.CreateStudy(name);
        foreach (var g in content.Groups)
        {
            repo.SaveGroupStyle(study.Id, g);
        }

        repo.SaveRecords(content.Records.Select(r => new StudyRecord
        {
            StudyId = study.Id, Group = r.Group, Latitude = r.Latitude, Longitude = r.Longitude, Date = r.Date, Note = r.Note,
            Source = r.Source.StartsWith("Photo:", StringComparison.Ordinal) ? "Sent photo:" + r.Source["Photo:".Length..] : r.Source,
            OriginalPosition = r.OriginalPosition, UncertaintyM = r.UncertaintyM, Visible = r.Visible,
            Recorder = r.Recorder, Determiner = r.Determiner, Abundance = r.Abundance, Habitat = r.Habitat, Status = r.Status,
                Qualifier = r.Qualifier, IdRemarks = r.IdRemarks,
        }).ToList());
        foreach (var f in content.Figures)
        {
            repo.SaveFigure(new Figure { StudyId = study.Id, Name = f.Name, Sort = f.Sort, Spec = FigureSpec.FromJson(f.Spec) });
        }

        return study;
    }
}
