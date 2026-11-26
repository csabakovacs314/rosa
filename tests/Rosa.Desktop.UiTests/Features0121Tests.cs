using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Rosa.Core.Figures;
using Rosa.Core.Import;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.12.1: dragging the map of a figure moves it by the whole drag; the page fits the preview in every layout.</summary>
public class Features0121Tests
{
    private const string Csv = """
        Species;Grid ref;Date
        Impatiens glandulifera;W 6720 7180;20/07/2024
        Buddleja davidii;W 7570 6870;12/06/2024
        """;

    private static async Task<(MainWindow W, MainViewModel Vm)> Figures(string layout)
    {
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        var w = new MainWindow { Width = 1440, Height = 900 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1440);
        vm.FigureLayoutIndex = layout == "Study" ? 2 : 0;
        vm.OpenFiguresCommand.Execute(null);
        var f = vm.Figures;
        var csv = Ui.Temp(".csv");
        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        File.WriteAllText(csv, Csv);
        f.Import.Load(csv);
        f.Import.ImportCommand.Execute(null);
        f.SetLayoutCommand.Execute(layout);
        f.Spec!.BaseMapIndex = (int)BaseMapKind.Plain;
        f.AreaChanged();
        Ui.Pump(20);
        return (w, vm);
    }

    private static (Image Picture, Border Desk) Preview(MainWindow w)
    {
        var view = w.GetVisualDescendants().OfType<FigurePreviewView>().Single(v => v.IsEffectivelyVisible);
        var pic = view.GetVisualDescendants().OfType<Image>().Single(i => i.Name == "Picture");
        var desk = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Desk");
        return (pic, desk);
    }

    [AvaloniaTheory]
    [InlineData("Studio")]
    [InlineData("Study")]
    public async Task Dragging_the_map_moves_it_by_the_whole_drag(string layout)
    {
        var (w, vm) = await Figures(layout);
        try
        {
            var f = vm.Figures;
            var (pic, _) = Preview(w);
            var panel = f.Preview.Layout!.Panels[0];
            var k = f.Preview.DipPerPt;
            // an empty spot of the map: the middle-left of the panel, away from the legend and the other parts
            var at = new Point((panel.Rect.Left + panel.Rect.Width * 0.3) * k, (panel.Rect.MidY + panel.Rect.Height * 0.1) * k);
            Assert.Null(FigureCanvas.ItemAt(f, f.Preview.ToPt(at.X, at.Y)));
            var start = pic.TranslatePoint(at, w)!.Value;
            var before = (panel.CentreX, panel.CentreY, panel.MetresPerPt);
            var pageAt = pic.TranslatePoint(new Point(0, 0), w)!.Value;

            // many small moves, as a real mouse sends them
            w.MouseDown(start, MouseButton.Left);
            for (var i = 1; i <= 30; i++)
            {
                w.MouseMove(start + new Point(i * 4, i * 2), RawInputModifiers.LeftMouseButton);
                Ui.Pump(1);
                // 0.14.1: the map itself follows the pointer while the mouse is down; the page stays where it is
                var now = f.Preview.Layout!.Panels[0];
                Assert.Equal(i * 4, (before.CentreX - now.CentreX) / before.MetresPerPt * k, 0);
                Assert.Equal(pageAt, pic.TranslatePoint(new Point(0, 0), w)!.Value);
            }

            w.MouseUp(start + new Point(120, 60), MouseButton.Left);
            Ui.Pump(10);

            var after = f.Preview.Layout!.Panels[0];
            var movedX = (before.CentreX - after.CentreX) / before.MetresPerPt * k;
            var movedY = (after.CentreY - before.CentreY) / before.MetresPerPt * k;
            Assert.Equal(120, movedX, 0); // before 0.12.1: about 40 % of the drag, depending on the number of moves
            Assert.Equal(60, movedY, 0);
            Assert.Equal(pageAt, pic.TranslatePoint(new Point(0, 0), w)!.Value);
            Assert.True(pic.RenderTransform == null || pic.RenderTransform.Value.IsIdentity);
            Assert.False(f.CurrentSpec!.AutoArea);
        }
        finally
        {
            w.Close();
        }
    }

    /// <summary>
    /// As in the real app: drawings are made in the background, one at a time, while the mouse keeps moving.
    /// The page never leaves its place and the last drawing is the one for where the mouse was let go.
    /// </summary>
    [AvaloniaFact]
    public async Task Dragging_with_background_drawing_ends_where_the_mouse_was_let_go()
    {
        var (w, vm) = await Figures("Studio");
        try
        {
            var f = vm.Figures;
            var (pic, _) = Preview(w);
            var panel = f.Preview.Layout!.Panels[0];
            var k = f.Preview.DipPerPt;
            var at = new Point((panel.Rect.Left + panel.Rect.Width * 0.3) * k, (panel.Rect.MidY + panel.Rect.Height * 0.1) * k);
            var start = pic.TranslatePoint(at, w)!.Value;
            var before = (panel.CentreX, panel.CentreY, panel.MetresPerPt);
            var pageAt = pic.TranslatePoint(new Point(0, 0), w)!.Value;
            PreviewEngine.Synchronous = false;
            var drawings = 0;
            f.Preview.Drawn += () => drawings++;

            w.MouseDown(start, MouseButton.Left);
            for (var i = 1; i <= 60; i++)
            {
                w.MouseMove(start + new Point(-i * 3, -i * 1.5), RawInputModifiers.LeftMouseButton);
                Ui.Pump(1);
                Thread.Sleep(4);
                Assert.Equal(pageAt, pic.TranslatePoint(new Point(0, 0), w)!.Value);
            }

            w.MouseUp(start + new Point(-180, -90), MouseButton.Left);
            Assert.True(Ui.WaitFor(() => !f.Preview.Busy), "the preview never finished drawing");
            Ui.Pump(5);
            var after = f.Preview.Layout!.Panels[0];
            Assert.Equal(-180, (before.CentreX - after.CentreX) / before.MetresPerPt * k, 0);
            Assert.Equal(-90, (after.CentreY - before.CentreY) / before.MetresPerPt * k, 0);
            Assert.Equal(pageAt, pic.TranslatePoint(new Point(0, 0), w)!.Value);
            Assert.InRange(drawings, 2, 61); // drawn while dragging, never more than one for each move
            Ui.Shot(w, "96-map-dragged");
        }
        finally
        {
            PreviewEngine.Synchronous = true;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task A_lost_mouse_does_not_leave_the_map_following_the_pointer()
    {
        var (w, vm) = await Figures("Studio");
        try
        {
            var f = vm.Figures;
            var (pic, _) = Preview(w);
            var panel = f.Preview.Layout!.Panels[0];
            var k = f.Preview.DipPerPt;
            var start = pic.TranslatePoint(new Point((panel.Rect.Left + panel.Rect.Width * 0.3) * k, panel.Rect.MidY * k), w)!.Value;
            var centre = f.CurrentSpec!.CentreLon;
            w.MouseDown(start, MouseButton.Left);
            w.MouseMove(start + new Point(40, 0), RawInputModifiers.LeftMouseButton);
            // the button comes up outside the window: the next move has no button
            w.MouseMove(start + new Point(80, 0), RawInputModifiers.None);
            Ui.Pump(5);
            Assert.Equal(centre, f.CurrentSpec!.CentreLon, 9); // back where it was
            w.MouseMove(start + new Point(160, 0), RawInputModifiers.None);
            Assert.Equal(centre, f.CurrentSpec!.CentreLon, 9);
            Assert.Equal(centre, Mercator.ToLatLon(f.Preview.Layout!.Panels[0].CentreX, f.Preview.Layout!.Panels[0].CentreY).Lon, 6);
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task The_page_fits_the_preview_in_Studio_and_Study()
    {
        var (w, vm) = await Figures("Studio");
        try
        {
            void Fits(string where)
            {
                Ui.Pump(10);
                var (pic, desk) = Preview(w);
                Assert.True(pic.Bounds.Height <= desk.Bounds.Height - 30, $"{where}: page {pic.Bounds.Height:0} high in a {desk.Bounds.Height:0} high preview");
                Assert.True(pic.Bounds.Width <= desk.Bounds.Width - 30, $"{where}: page {pic.Bounds.Width:0} wide in a {desk.Bounds.Width:0} wide preview");
            }

            Fits("Studio");
            vm.Figures.SetLayoutCommand.Execute("Study");
            Fits("Study");
            vm.Figures.SetLayoutCommand.Execute("Studio");
            Fits("Studio again");
            w.Height = 700;
            Fits("smaller window");
        }
        finally
        {
            w.Close();
        }
    }
}
