using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Views;

public partial class NameSpeciesView : UserControl
{
    private NameSpeciesViewModel? _vm;

    public NameSpeciesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.NameReset -= ResetBox;
            }

            _vm = DataContext as NameSpeciesViewModel;
            if (_vm != null)
            {
                _vm.NameReset += ResetBox;
            }
        };
    }

    /// <summary>
    /// The next record is up: the box forgets the entry chosen for the last one (it would write it back into the
    /// text), and the keyboard is in the box again.
    /// </summary>
    private void ResetBox()
    {
        NameBox.SelectedItem = null;
        NameBox.ItemsSource = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm is { } vm && NameBox.Text != vm.Species)
            {
                NameBox.SelectedItem = null;
                NameBox.Text = vm.Species;
            }

            if (IsEffectivelyVisible)
            {
                NameBox.Focus();
            }
        }, DispatcherPriority.Background);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            // the keyboard starts in the name box: typing is the common case
            Dispatcher.UIThread.Post(() => NameBox.Focus(), DispatcherPriority.Background);
        }
    }
}
