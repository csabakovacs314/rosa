using System.Globalization;
using Avalonia.Data.Converters;

namespace Rosa.Desktop.ViewModels;

/// <summary>0.15.0: small converters of the field day views.</summary>
public static class FieldConverters
{
    /// <summary>250 → "250 m", 2000 → "2 km".</summary>
    public static readonly IValueConverter Metres = new FuncValueConverter<double, string>(m =>
        m < 1000 ? m.ToString("0", CultureInfo.InvariantCulture) + " m" : (m / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " km");

    /// <summary>Scientific names in italics.</summary>
    public static readonly IValueConverter Italic = new FuncValueConverter<bool, Avalonia.Media.FontStyle>(b => b ? Avalonia.Media.FontStyle.Italic : Avalonia.Media.FontStyle.Normal);
}
