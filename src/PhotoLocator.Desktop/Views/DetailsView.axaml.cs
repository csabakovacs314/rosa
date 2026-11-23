using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PhotoLocator.Desktop.ViewModels;

namespace PhotoLocator.Desktop.Views;

public partial class DetailsView : UserControl
{
    public DetailsView()
    {
        InitializeComponent();
        PreviewBorder.DoubleTapped += (_, _) => (DataContext as MainViewModel)?.OpenViewerCommand.Execute(null);
        MainWindow.EnableDrag(PreviewBorder, _ => (DataContext as MainViewModel)?.SelectedPhoto?.Id);
    }

    private void OnNotesLostFocus(object? sender, RoutedEventArgs e) => (DataContext as MainViewModel)?.SaveNotesCommand.Execute(null);
}
