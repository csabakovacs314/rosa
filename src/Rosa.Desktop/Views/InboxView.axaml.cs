using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Rosa.Desktop.Views;

public partial class InboxView : UserControl
{
    public InboxView() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            // the keyboard starts on the study choice, the first control of the dialog
            Dispatcher.UIThread.Post(() => InboxStudy.Focus(), DispatcherPriority.Background);
        }
    }
}
