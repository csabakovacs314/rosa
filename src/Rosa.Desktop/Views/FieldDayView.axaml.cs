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
    private IdentifyWindow? _identify;

    public FieldDayView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        PlantList.DoubleTapped += OnPlantDoubleTapped;
        DataContextChanged += (_, _) =>
        {
            if (_vm != null)
            {
                _vm.NameReset -= ResetBox;
                _vm.PropertyChanged -= OnVmChanged;
            }

            _vm = DataContext as FieldDayViewModel;
            if (_vm != null)
            {
                _vm.NameReset += ResetBox;
                _vm.PropertyChanged += OnVmChanged;
            }
        };
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FieldDayViewModel.IdentifyOpen) or nameof(FieldDayViewModel.IsOpen))
        {
            if (_vm is { IsOpen: false, IdentifyOpen: true } vm)
            {
                vm.IdentifyOpen = false;
            }

            IdentifyChanged();
        }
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

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_vm is not { } vm || !vm.IsOpen)
        {
            return;
        }

        if (e.Key == Key.I && e.KeyModifiers == KeyModifiers.None && !FieldKeys.InText(e) && vm.OpenIdentifyCommand.CanExecute(null))
        {
            vm.OpenIdentifyCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // 0.16.6: Delete removes the photo in the photo strip, or the plant in the list of plants (both ask first)
        if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && !FieldKeys.InText(e) && e.Source is Visual v)
        {
            if (v == PlantPhotoStrip || v.FindAncestorOfType<ListBox>() == PlantPhotoStrip)
            {
                if (vm.RemovePhotoCommand.CanExecute(null))
                {
                    vm.RemovePhotoCommand.Execute(null);
                }

                e.Handled = true;
                return;
            }

            if (v == PlantList || v.FindAncestorOfType<ListBox>() == PlantList)
            {
                if (vm.RemovePlantCommand.CanExecute(null))
                {
                    vm.RemovePlantCommand.Execute(null);
                }

                e.Handled = true;
                return;
            }
        }

        FieldKeys.Handle(vm, e, FieldNameBox);
    }

    /// <summary>Opens and closes the Identify window as the view model asks; the window closing itself tells it back.</summary>
    private void IdentifyChanged()
    {
        if (_vm is not { } vm)
        {
            return;
        }

        if (vm.IdentifyOpen && _identify == null)
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            _identify = new IdentifyWindow { DataContext = vm };
            _identify.Place(owner, vm.AppSettings);
            _identify.Closed += (_, _) =>
            {
                _identify = null;
                if (_vm is { IdentifyOpen: true } v)
                {
                    v.IdentifyOpen = false;
                }

                Dispatcher.UIThread.Post(() => PlantList.Focus(), DispatcherPriority.Background);
            };
            if (owner != null)
            {
                _identify.Show(owner);
            }
            else
            {
                _identify.Show();
            }
        }
        else if (!vm.IdentifyOpen && _identify is { } w)
        {
            _identify = null;
            w.Close();
        }
    }

    /// <summary>For tests: the open Identify window.</summary>
    public IdentifyWindow? Identify => _identify;

    private void OnPlantDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm is { } vm && vm.OpenIdentifyCommand.CanExecute(null))
        {
            vm.OpenIdentifyCommand.Execute(null);
            e.Handled = true;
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
