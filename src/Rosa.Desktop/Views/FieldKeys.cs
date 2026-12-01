using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Views;

/// <summary>0.16.1: the decision keys, shared by the field day screen and the Identify window.</summary>
internal static class FieldKeys
{
    public static bool InText(KeyEventArgs e) =>
        e.Source is TextBox || (e.Source as Visual)?.FindAncestorOfType<AutoCompleteBox>() != null || e.Source is AutoCompleteBox;

    /// <summary>
    /// Keys of the field day screen and of the Identify window. In the name box only Enter is taken (it uses the typed name; the box's own list
    /// keeps Enter while it is open). Elsewhere: Enter uses the name in the box or Pl@ntNet's first suggestion, 1 to 9
    /// a suggestion, J/K next and previous plant, U uncertain, S same as before, X not a record, Ctrl+Z undo.
    /// </summary>
    public static void Handle(FieldDayViewModel vm, KeyEventArgs e, AutoCompleteBox nameBox)
    {
        var inText = InText(e);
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
            if (e.Key == Key.Enter && !nameBox.IsDropDownOpen && vm.UseCommand.CanExecute(null))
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
}
