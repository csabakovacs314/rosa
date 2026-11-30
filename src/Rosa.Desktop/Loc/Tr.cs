using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Rosa.Core.Text;

namespace Rosa.Desktop.Loc;

/// <summary>
/// 0.16.0: a fixed text of a view in the interface language: <c>Text="{l:T 'Add photos'}"</c>.
/// The language is set before the window is made and changes only with a restart, so the text is read once.
/// </summary>
public sealed class TExtension : MarkupExtension
{
    public TExtension()
    {
    }

    public TExtension(string text) => Text = text;

    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}

/// <summary>
/// 0.16.0: texts that come from a view model (<c>{Binding Note, Converter={x:Static l:Tr.Ui}}</c>) in the interface
/// language. View models keep writing English; only what is shown changes. Anything that is not a string passes.
/// </summary>
public sealed class Tr : IValueConverter
{
    public static readonly Tr Ui = new();

    /// <summary>A binding with a text around it: ConverterParameter='Preview of {0}' instead of StringFormat.</summary>
    public static readonly TrFormat Format = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s && !L.IsEnglishUi ? L.T(s) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value;
}

/// <summary>0.16.0: StringFormat texts of views in the interface language (the parameter is the English format).</summary>
public sealed class TrFormat : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var format = parameter as string ?? "{0}";
        var shown = value is string s ? L.T(s) : value;
        return string.Format(L.UiCulture, L.T(format), shown);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value;
}
