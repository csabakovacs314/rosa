using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using Rosa.Core.Figures;
using Rosa.Desktop.Figures;

namespace Rosa.Desktop.ViewModels;

/// <summary>The look of one figure, for the settings panel. Every change is saved and drawn again by the owner.</summary>
public sealed class FigureSpecViewModel : ObservableObject
{
    private readonly Action _changed;

    public FigureSpecViewModel(FigureSpec spec, Action changed)
    {
        Spec = spec;
        _changed = changed;
    }

    public FigureSpec Spec { get; }

    private void Set<T>(T current, T value, Action<FigureSpec, T> apply, [CallerMemberName] string? name = null, params string[] also)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
        {
            return;
        }

        apply(Spec, value);
        OnPropertyChanged(name);
        foreach (var n in also)
        {
            OnPropertyChanged(n);
        }

        _changed();
    }

    /// <summary>Called after the area or size changed elsewhere (dragging the map, a preset).</summary>
    public void RaiseAll() => OnPropertyChanged(string.Empty);

    // ----- Size -----

    public IReadOnlyList<string> SizeNames { get; } = FigureSpec.Sizes.Select(s => s.Name).Append("Own size").ToList();

    public int SizeIndex
    {
        get
        {
            var i = FigureSpec.Sizes.ToList().FindIndex(s => Math.Abs(s.W - Spec.WidthCm) < 0.05 && Math.Abs(s.H - Spec.HeightCm) < 0.05);
            return i < 0 ? FigureSpec.Sizes.Count : i;
        }
        set
        {
            if (value < 0 || value >= FigureSpec.Sizes.Count || value == SizeIndex)
            {
                OnPropertyChanged(nameof(IsOwnSize));
                return;
            }

            Spec.WidthCm = FigureSpec.Sizes[value].W;
            Spec.HeightCm = FigureSpec.Sizes[value].H;
            OnPropertyChanged(string.Empty);
            _changed();
        }
    }

    public bool IsOwnSize => SizeIndex == FigureSpec.Sizes.Count;

    public double WidthCm
    {
        get => Spec.WidthCm;
        set => Set(Spec.WidthCm, Math.Clamp(Math.Round(value, 1), 3, 40), (s, v) => s.WidthCm = v, also: new[] { nameof(SizeIndex), nameof(SizeText) });
    }

    public double HeightCm
    {
        get => Spec.HeightCm;
        set => Set(Spec.HeightCm, Math.Clamp(Math.Round(value, 1), 3, 40), (s, v) => s.HeightCm = v, also: new[] { nameof(SizeIndex), nameof(SizeText) });
    }

    public IReadOnlyList<int> DpiChoices { get; } = new[] { 150, 300, 600 };

    public int Dpi
    {
        get => Spec.Dpi;
        set => Set(Spec.Dpi, value, (s, v) => s.Dpi = v, also: nameof(SizeText));
    }

    public string SizeText => FigureExport.SizeText(Spec);

    // ----- Look -----

    public IReadOnlyList<string> StyleNames { get; } = new[] { "Journal: plain map, prints in grey", "Report: pale street map", "Field: satellite picture, numbers" };

    public int StyleIndex
    {
        get => (int)Spec.Style;
        set
        {
            if (value < 0 || value > 2)
            {
                return;
            }

            Spec.ApplyStyle((FigureStyle)value);
            OnPropertyChanged(string.Empty);
            _changed();
        }
    }

    public IReadOnlyList<string> BaseMapNames { get; } = new[]
    {
        "Plain: coast, rivers, towns (offline)", "Street map, pale grey", "Street map (OpenStreetMap)", "Terrain (OpenTopoMap)", "Satellite (non-commercial use)", "None",
    };

    public int BaseMapIndex
    {
        get => (int)Spec.BaseMap;
        set => Set((int)Spec.BaseMap, value, (s, v) => s.BaseMap = (BaseMapKind)v, also: new[] { nameof(CoarseWarning), nameof(CreditText) });
    }

    public bool BlackAndWhite
    {
        get => Spec.BlackAndWhite;
        set => Set(Spec.BlackAndWhite, value, (s, v) => s.BlackAndWhite = v);
    }

    public double MarkerSizePt
    {
        get => Spec.MarkerSizePt;
        set => Set(Spec.MarkerSizePt, Math.Clamp(Math.Round(value * 2) / 2, 3, 20), (s, v) => s.MarkerSizePt = v);
    }

    public double FontSizePt
    {
        get => Spec.FontSizePt;
        set => Set(Spec.FontSizePt, Math.Clamp(Math.Round(value * 2) / 2, 5, 16), (s, v) => s.FontSizePt = v);
    }

    // ----- On the map -----

    public bool Legend { get => Spec.Legend; set => Set(Spec.Legend, value, (s, v) => s.Legend = v); }
    public bool LegendCounts { get => Spec.LegendCounts; set => Set(Spec.LegendCounts, value, (s, v) => s.LegendCounts = v); }
    public bool MarkInvasive { get => Spec.MarkInvasive; set => Set(Spec.MarkInvasive, value, (s, v) => s.MarkInvasive = v); }

    public string LegendTitle
    {
        get => Spec.LegendTitle ?? "";
        set => Set(Spec.LegendTitle ?? "", value, (s, v) => s.LegendTitle = string.IsNullOrWhiteSpace(v) ? null : v);
    }

    public bool ScaleBar { get => Spec.ScaleBar; set => Set(Spec.ScaleBar, value, (s, v) => s.ScaleBar = v); }
    public bool NorthArrow { get => Spec.NorthArrow; set => Set(Spec.NorthArrow, value, (s, v) => s.NorthArrow = v); }
    public bool Inset { get => Spec.Inset; set => Set(Spec.Inset, value, (s, v) => s.Inset = v); }
    public bool Grid { get => Spec.Grid; set => Set(Spec.Grid, value, (s, v) => s.Grid = v); }
    public bool Numbers { get => Spec.Numbers; set => Set(Spec.Numbers, value, (s, v) => s.Numbers = v); }
    public bool SpreadOverlaps { get => Spec.SpreadOverlaps; set => Set(Spec.SpreadOverlaps, value, (s, v) => s.SpreadOverlaps = v); }
    public bool PlaceLabels { get => Spec.PlaceLabels; set => Set(Spec.PlaceLabels, value, (s, v) => s.PlaceLabels = v); }
    public bool Frame { get => Spec.Frame; set => Set(Spec.Frame, value, (s, v) => s.Frame = v); }

    public string Title
    {
        get => Spec.Title ?? "";
        set => Set(Spec.Title ?? "", value, (s, v) => s.Title = string.IsNullOrWhiteSpace(v) ? null : v);
    }

    public IReadOnlyList<string> CornerNames { get; } = new[] { "Top left", "Top right", "Bottom left", "Bottom right" };

    public int LegendCorner { get => (int)Spec.LegendCorner; set => Set((int)Spec.LegendCorner, value, (s, v) => s.LegendCorner = (Corner)v); }
    public int ScaleCorner { get => (int)Spec.ScaleCorner; set => Set((int)Spec.ScaleCorner, value, (s, v) => s.ScaleCorner = (Corner)v); }
    public int NorthCorner { get => (int)Spec.NorthCorner; set => Set((int)Spec.NorthCorner, value, (s, v) => s.NorthCorner = (Corner)v); }
    public int InsetCorner { get => (int)Spec.InsetCorner; set => Set((int)Spec.InsetCorner, value, (s, v) => s.InsetCorner = (Corner)v); }

    // ----- Records -----

    public IReadOnlyList<string> PanelNames { get; } = new[] { "One map", "One small map per year (spread over time)", "One small map per species" };

    public int PanelsIndex
    {
        get => (int)Spec.Panels;
        set => Set((int)Spec.Panels, value, (s, v) => s.Panels = (SmallMultiples)v);
    }

    public IReadOnlyList<string> GridSquareNames { get; } = new[] { "Points", "1 km squares", "2 km squares (tetrads)", "10 km squares" };
    private static readonly int[] SquareKm = { 0, 1, 2, 10 };

    public int GridSquareIndex
    {
        get => Math.Max(0, Array.IndexOf(SquareKm, Spec.GridSquareKm));
        set => Set(Spec.GridSquareKm, SquareKm[Math.Clamp(value, 0, 3)], (s, v) => s.GridSquareKm = v);
    }

    public IReadOnlyList<string> BlurNames { get; } = new[] { "Exact positions", "Rounded to 1 km", "Rounded to 10 km (sensitive sites)" };
    private static readonly int[] BlurKm = { 0, 1, 10 };

    public int BlurIndex
    {
        get => Math.Max(0, Array.IndexOf(BlurKm, Spec.BlurKm));
        set => Set(Spec.BlurKm, BlurKm[Math.Clamp(value, 0, 2)], (s, v) => s.BlurKm = v);
    }

    public string FromYear
    {
        get => Spec.FromYear?.ToString(CultureInfo.InvariantCulture) ?? "";
        set => Set(Spec.FromYear, int.TryParse(value, out var y) && y is > 1800 and < 2200 ? y : null, (s, v) => s.FromYear = v);
    }

    public string ToYear
    {
        get => Spec.ToYear?.ToString(CultureInfo.InvariantCulture) ?? "";
        set => Set(Spec.ToYear, int.TryParse(value, out var y) && y is > 1800 and < 2200 ? y : null, (s, v) => s.ToYear = v);
    }

    // ----- 0.14.0: published records, monitoring -----

    public bool KnownRecords { get => Spec.KnownRecords; set => Set(Spec.KnownRecords, value, (s, v) => s.KnownRecords = v); }
    public bool StatusSymbols { get => Spec.StatusSymbols; set => Set(Spec.StatusSymbols, value, (s, v) => s.StatusSymbols = v); }
    public bool LatestPerSite { get => Spec.LatestPerSite; set => Set(Spec.LatestPerSite, value, (s, v) => s.LatestPerSite = v); }

    public decimal SiteRadiusM
    {
        get => Spec.SiteRadiusM;
        set => Set(Spec.SiteRadiusM, (int)Math.Clamp(value, 5, 2000), (s, v) => s.SiteRadiusM = v);
    }

    public decimal NoveltyKm
    {
        get => Spec.NoveltyKm;
        set => Set(Spec.NoveltyKm, (int)Math.Clamp(value, 1, 200), (s, v) => s.NoveltyKm = v);
    }

    public string Caption
    {
        get => Spec.Caption ?? "";
        set => Set(Spec.Caption ?? "", value, (s, v) => s.Caption = string.IsNullOrWhiteSpace(v) ? null : v);
    }

    // ----- Notes for the person -----

    public bool CoarseWarning => Spec.BaseMap == BaseMapKind.Plain && Spec.WidthKm < BaseMapData.CoarseBelowKm;

    public string CreditText => TileFetcher.Credit(Spec.BaseMap);

    public string AreaText => string.Create(CultureInfo.InvariantCulture, $"{Spec.WidthKm:0.#} km across, centre {Spec.CentreLat:0.####}, {Spec.CentreLon:0.####}");

    public void AreaChanged()
    {
        OnPropertyChanged(nameof(AreaText));
        OnPropertyChanged(nameof(CoarseWarning));
    }
}
