using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Figures;
using Rosa.Core.Places;

namespace Rosa.Desktop.ViewModels;

public sealed record ImportPreviewRow(string Row, string Group, string Position, string Place, string Date, string Problem)
{
    public bool HasProblem => Problem.Length > 0;
}

/// <summary>
/// A colleague's table: the app guesses which column is what, shows the first rows with the nearest town (so a wrong
/// coordinate system is seen at once) and imports. Every guess can be changed.
/// </summary>
public sealed partial class TableImportViewModel : ObservableObject
{
    private readonly Func<IEnumerable<ImportedRow>, string, int> _add;
    private TableImport? _table;
    private bool _loading;

    public TableImportViewModel(FiguresViewModel figures) : this((rows, source) => figures.AddImported(rows, source))
    {
        _figures = figures;
    }

    public TableImportViewModel(Func<IEnumerable<ImportedRow>, string, int> add) => _add = add;

    private readonly FiguresViewModel? _figures;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _fileName = "";

    [ObservableProperty]
    private string _error = "";

    public ObservableCollection<string> Columns { get; } = new();
    public ObservableCollection<ImportPreviewRow> PreviewRows { get; } = new();

    [ObservableProperty] private int _groupColumn;
    [ObservableProperty] private int _latColumn;
    [ObservableProperty] private int _lonColumn;
    [ObservableProperty] private int _refColumn;
    [ObservableProperty] private int _eastColumn;
    [ObservableProperty] private int _northColumn;
    [ObservableProperty] private int _dateColumn;
    [ObservableProperty] private int _noteColumn;
    [ObservableProperty] private int _recorderColumn;
    [ObservableProperty] private int _determinerColumn;
    [ObservableProperty] private int _abundanceColumn;
    [ObservableProperty] private int _habitatColumn;
    [ObservableProperty] private int _coordinateIndex;

    public IReadOnlyList<string> CoordinateNames { get; } = new[]
    {
        "Find out from the table", "Degrees (latitude, longitude)", "Grid references (W 7570 6870, TQ 30 80)", "ITM easting and northing",
        "Irish Grid easting and northing", "British National Grid easting and northing",
    };

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private int _readyCount;

    partial void OnGroupColumnChanged(int value) => Reread();
    partial void OnLatColumnChanged(int value) => Reread();
    partial void OnLonColumnChanged(int value) => Reread();
    partial void OnRefColumnChanged(int value) => Reread();
    partial void OnEastColumnChanged(int value) => Reread();
    partial void OnNorthColumnChanged(int value) => Reread();
    partial void OnDateColumnChanged(int value) => Reread();
    partial void OnNoteColumnChanged(int value) => Reread();
    partial void OnRecorderColumnChanged(int value) => Reread();
    partial void OnDeterminerColumnChanged(int value) => Reread();
    partial void OnAbundanceColumnChanged(int value) => Reread();
    partial void OnHabitatColumnChanged(int value) => Reread();

    /// <summary>0.14.0: present, treated or no longer found.</summary>
    [ObservableProperty]
    private int _statusColumn;

    partial void OnStatusColumnChanged(int value) => Reread();
    partial void OnCoordinateIndexChanged(int value) => Reread();

    public void Load(string path)
    {
        try
        {
            Error = "";
            _table = TableImport.Load(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _table = null;
            FileName = Path.GetFileName(path);
            Error = "The file could not be read: " + ex.Message;
            Columns.Clear();
            PreviewRows.Clear();
            Summary = "";
            ReadyCount = 0;
            IsOpen = true;
            return;
        }

        FileName = _table.SourceName;
        _loading = true;
        Columns.Clear();
        Columns.Add("(none)");
        foreach (var h in _table.Headers)
        {
            Columns.Add(h);
        }

        var m = _table.Guess();
        GroupColumn = m.Group + 1;
        LatColumn = m.Latitude + 1;
        LonColumn = m.Longitude + 1;
        RefColumn = m.GridRef + 1;
        EastColumn = m.Easting + 1;
        NorthColumn = m.Northing + 1;
        DateColumn = m.Date + 1;
        NoteColumn = m.Note + 1;
        RecorderColumn = m.Recorder + 1;
        DeterminerColumn = m.Determiner + 1;
        AbundanceColumn = m.Abundance + 1;
        HabitatColumn = m.Habitat + 1;
        StatusColumn = m.Status + 1;
        CoordinateIndex = 0;
        _loading = false;
        Reread();
        IsOpen = true;
    }

    private ColumnMap Map() => new()
    {
        Group = GroupColumn - 1, Latitude = LatColumn - 1, Longitude = LonColumn - 1, GridRef = RefColumn - 1, Easting = EastColumn - 1,
        Northing = NorthColumn - 1, Date = DateColumn - 1, Note = NoteColumn - 1, Coordinates = (CoordinateKind)CoordinateIndex,
        Recorder = RecorderColumn - 1, Determiner = DeterminerColumn - 1, Abundance = AbundanceColumn - 1, Habitat = HabitatColumn - 1,
        Status = StatusColumn - 1,
    };

    private IReadOnlyList<ImportedRow> _rows = Array.Empty<ImportedRow>();

    private void Reread()
    {
        if (_loading || _table == null)
        {
            return;
        }

        _rows = _table.Read(Map());
        PreviewRows.Clear();
        foreach (var r in _rows.Take(8))
        {
            PreviewRows.Add(new ImportPreviewRow(r.RowNumber.ToString(CultureInfo.InvariantCulture), r.Group,
                r.Latitude is { } la ? string.Create(CultureInfo.InvariantCulture, $"{la:0.0000}, {r.Longitude:0.0000}") : "",
                r.Latitude is { } lat ? PlaceIndex.Shared.Nearest(lat, r.Longitude!.Value, 200)?.Display ?? "far from any town" : "",
                r.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", r.Problem ?? ""));
        }

        ReadyCount = _rows.Count(r => r.Latitude != null);
        var bad = _rows.Where(r => r.Latitude == null).ToList();
        var groups = _rows.Where(r => r.Latitude != null).Select(r => r.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Summary = $"{_rows.Count} rows: {ReadyCount} with a position, {groups} species or groups." +
                  (bad.Count > 0 ? $" Left out: {bad.Count} (rows {string.Join(", ", bad.Take(6).Select(b => b.RowNumber))}{(bad.Count > 6 ? ", ..." : "")}): {bad[0].Problem}." : "");
        ImportCommand.NotifyCanExecuteChanged();
    }

    private bool CanImport() => ReadyCount > 0;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private void Import()
    {
        var n = _add(_rows, FileName);
        IsOpen = false;
        _figures?.Main.ShowMessage(n == 1 ? "Imported 1 record." : $"Imported {n} records.", $"From {FileName}. The species column became the groups, each with its own symbol.", warning: false);
    }

    [RelayCommand]
    private void Cancel() => IsOpen = false;
}
