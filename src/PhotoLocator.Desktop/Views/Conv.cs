using Avalonia.Data.Converters;

namespace PhotoLocator.Desktop.Views;

/// <summary>Small converters for XAML.</summary>
public static class Conv
{
    public static readonly IValueConverter AtLeast1 = new FuncValueConverter<int, bool>(v => v >= 1);
    public static readonly IValueConverter AtLeast2 = new FuncValueConverter<int, bool>(v => v >= 2);
    public static readonly IValueConverter AtLeast3 = new FuncValueConverter<int, bool>(v => v >= 3);
    public static readonly IValueConverter AtLeast4 = new FuncValueConverter<int, bool>(v => v >= 4);
    public static readonly IValueConverter AtLeast5 = new FuncValueConverter<int, bool>(v => v >= 5);
    public static readonly IValueConverter RotateTransform = new FuncValueConverter<int, Avalonia.Media.ITransform>(a => new Avalonia.Media.RotateTransform(a));
}
