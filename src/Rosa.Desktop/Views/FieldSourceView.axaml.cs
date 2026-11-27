using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Rosa.Desktop.Views;

public partial class FieldSourceView : UserControl
{
    public FieldSourceView() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            // the keyboard starts on the first place to choose
            Dispatcher.UIThread.Post(() =>
            {
                if (SourcePlaces.ContainerFromIndex(0) is Control first)
                {
                    first.Focus();
                }
                else
                {
                    PickFieldFolder.Focus();
                }
            }, DispatcherPriority.Background);
        }
    }
}
