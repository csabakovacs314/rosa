using Rosa.Core.Models;
using Rosa.Core.Species;

namespace Rosa.Desktop.ViewModels;

/// <summary>0.14.1: naming the records of a group that has no species name yet (dialog "Name the species").</summary>
public sealed partial class FiguresViewModel
{
    private NameSpeciesViewModel? _naming;

    public NameSpeciesViewModel Naming => _naming ??= new NameSpeciesViewModel(_main, this);

    internal void OpenNaming(GroupItem g) =>
        Naming.Open(g.Name, Records.Where(r => string.Equals(r.Record.Group, g.Name, StringComparison.OrdinalIgnoreCase)).ToList());

    /// <summary>
    /// Gives records a species name. Their photos get it too when they had none (as the field day inbox does),
    /// so the library, the next figure and the voucher sheets agree. Returns the number of photos that got it.
    /// </summary>
    internal int NameRecords(IReadOnlySet<long> recordIds, string name, SpeciesSource source, double? score)
    {
        if (CurrentStudy == null || string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        name = name.Trim();
        var hit = _records.Where(r => recordIds.Contains(r.Id)).ToList();
        if (hit.Count == 0)
        {
            return 0;
        }

        foreach (var r in hit)
        {
            r.Group = name;
        }

        _main.Repository.SaveRecords(hit);
        var photos = _main.AllPhotos.ToDictionary(p => p.Id);
        var unnamed = hit.Where(r => r.PhotoId is { } id && photos.ContainsKey(id)).Select(r => photos[r.PhotoId!.Value])
            .Where(p => !p.HasSpecies).Distinct().ToList();
        if (unnamed.Count > 0)
        {
            _main.SetSpecies(unnamed, name, source, score);
        }

        Reload();
        return unnamed.Count;
    }
}
