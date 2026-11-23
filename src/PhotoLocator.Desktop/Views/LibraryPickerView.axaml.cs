using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PhotoLocator.Desktop.ViewModels;

namespace PhotoLocator.Desktop.Views;

public partial class LibraryPickerView : UserControl
{
    public LibraryPickerView()
    {
        InitializeComponent();
        // Space ticks the photo with the focus (the list itself only moves the focus)
        PickerList.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);
    }

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && DataContext is LibraryPickerViewModel vm)
        {
            vm.ToggleFocused();
            e.Handled = true;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            // the keyboard starts in the search box
            Dispatcher.UIThread.Post(() => PickerSearch.Focus(), DispatcherPriority.Background);
        }
    }
}
