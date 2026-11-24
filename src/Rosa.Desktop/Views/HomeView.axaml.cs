using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Rosa.Desktop.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        // five cards in a row on a wide window, fewer on a narrow one (each card stays at least about 200 px wide)
        SizeChanged += (_, e) => Columns(e.NewSize.Width);
        StepList.LayoutUpdated += (_, _) => Columns(Bounds.Width);
    }

    private void Columns(double width)
    {
        if (StepList.GetVisualDescendants().OfType<UniformGrid>().FirstOrDefault() is not { } grid || width <= 0)
        {
            return;
        }

        var n = width >= 1100 ? 5 : width >= 700 ? 3 : width >= 480 ? 2 : 1;
        if (grid.Columns != n)
        {
            grid.Columns = n;
        }
    }
}
