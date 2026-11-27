using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Views;

public partial class FieldDayView : UserControl
{
    private FieldDayViewModel? _vm;

    public FieldDayView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.NameReset -= ResetBox;
            }

            _vm = DataContext as FieldDayViewModel;
            if (_vm != null)
            {
                _vm.NameReset += ResetBox;
            }
        };
    }

    /// <summary>The next plant is up: the name box forgets the last choice and shows this plant's name.</summary>
    private void ResetBox()
    {
        FieldNameBox.SelectedItem = null;
        FieldNameBox.ItemsSource = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm is { } vm && FieldNameBox.Text != vm.Species)
            {
                FieldNameBox.SelectedItem = null;
                FieldNameBox.Text = vm.Species;
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Keys of the field day screen. In the name box only Enter is taken (it uses the typed name; the box's own list
    /// keeps Enter while it is open). Elsewhere: Enter uses the name in the box or Pl@ntNet's first suggestion, 1 to 9
    /// a suggestion, J/K next and previous plant, U uncertain, S same as before, X not a record, Ctrl+Z undo.
    /// </summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_vm is not { } vm || !vm.IsOpen)
        {
            return;
        }

        var inText = e.Source is TextBox || (e.Source as Visual)?.FindAncestorOfType<AutoCompleteBox>() != null || e.Source is AutoCompleteBox;
        if (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !inText)
        {
            vm.UndoCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (inText)
        {
            if (e.Key == Key.Enter && !FieldNameBox.IsDropDownOpen && vm.UseCommand.CanExecute(null))
            {
                vm.UseCommand.Execute(null);
                e.Handled = true;
            }

            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                if (vm.UseCommand.CanExecute(null))
                {
                    vm.UseCommand.Execute(null);
                }
                else
                {
                    vm.UseSuggestion(1);
                }

                e.Handled = true;
                break;
            case >= Key.D1 and <= Key.D9:
                e.Handled = vm.UseSuggestion(e.Key - Key.D0);
                break;
            case >= Key.NumPad1 and <= Key.NumPad9:
                e.Handled = vm.UseSuggestion(e.Key - Key.NumPad0);
                break;
            case Key.J:
                vm.NextCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.K:
                vm.PreviousCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.U when vm.UncertainCommand.CanExecute(null):
                vm.UncertainCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S when vm.SameAsBeforeCommand.CanExecute(null):
                vm.SameAsBeforeCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.X when vm.SkipCommand.CanExecute(null):
                vm.SkipCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            Dispatcher.UIThread.Post(() => PlantList.Focus(), DispatcherPriority.Background);
        }
    }
}
