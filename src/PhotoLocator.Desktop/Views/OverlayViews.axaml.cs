using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PhotoLocator.Desktop.ViewModels;

namespace PhotoLocator.Desktop.Views;

public partial class OverlayViews : UserControl
{
    public OverlayViews()
    {
        InitializeComponent();
        PaletteBox.AddHandler(KeyDownEvent, OnPaletteKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        PaletteList.DoubleTapped += (_, _) => Vm?.RunPaletteCommandCommand.Execute(null);
        DataContextChanged += (_, _) =>
        {
            if (Vm is { } vm)
            {
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.IsPaletteOpen) && vm.IsPaletteOpen)
                    {
                        Dispatcher.UIThread.Post(() => PaletteBox.Focus(), DispatcherPriority.Input);
                    }
                };
            }
        };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void OnPaletteKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Vm?.MovePaletteSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                Vm?.MovePaletteSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                Vm?.RunPaletteCommandCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                if (Vm != null)
                {
                    Vm.IsPaletteOpen = false;
                }

                e.Handled = true;
                break;
        }
    }

    private void OnScrimPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Vm != null)
        {
            Vm.IsPaletteOpen = false;
        }
    }

    private void OnHistoryScrimPressed(object? sender, PointerPressedEventArgs e) => OnCloseHistory(null, new RoutedEventArgs());

    private void OnCloseHistory(object? sender, RoutedEventArgs e)
    {
        if (Vm != null)
        {
            Vm.IsHistoryOpen = false;
        }
    }
}
