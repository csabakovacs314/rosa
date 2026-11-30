using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Rosa.Core.Storage;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop;

public partial class App : Application
{
    /// <summary>Set by Program when this is the first window for the library.</summary>
    public static SingleInstance? Instance { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var repo = new PhotoRepository(AppPaths.DatabasePath);
            Core.Species.SpeciesIndex.Shared = new Core.Species.SpeciesIndex(AppPaths.DataFolder);
            var settings = AppSettings.Load();
            Languages.Apply(settings, this);
            var window = new MainWindow();
            window.ApplySettings(settings);
            window.ApplyTheme(settings.Theme);
            var vm = new MainViewModel(repo, window, settings);
            window.DataContext = vm;
            desktop.MainWindow = window;
            vm.Load();
            vm.SelectFilter(settings.Filter);
            if (LibraryUpgrade.Last is { } moved)
            {
                vm.ShowMessage(moved.Title, moved.Detail, moved.Warning);
            }
            if (settings.MapView && vm.LibraryCount > 0)
            {
                vm.ShowMapCommand.Execute(null);
            }
            else if (settings.GridView && vm.LibraryCount > 0)
            {
                vm.ShowGridCommand.Execute(null);
            }

            // Files or folders given on the command line (drag onto the exe, "Open with", Send to) are added
            var paths = (desktop.Args ?? Array.Empty<string>()).Where(a => File.Exists(a) || Directory.Exists(a)).ToList();
            window.Opened += (_, _) =>
            {
                if (paths.Count > 0)
                {
                    vm.ImportPathsCommand.Execute(paths);
                }
                else if (!settings.TourDone && vm.LibraryCount > 0)
                {
                    vm.StartTourCommand.Execute(null);
                }

                if (!settings.ResearchUseConfirmed && LibraryUpgrade.Last == null && paths.Count == 0)
                {
                    vm.ShowResearchNotice();
                }

                vm.CatchUpWatchedFolders();
                _ = vm.UpgradeLibraryAsync();
                _ = vm.PrepareSpeciesAsync();
            };

            // A later start (Send to, a second double-click) hands its files to this window
            if (Instance != null)
            {
                Instance.Received += received => Dispatcher.UIThread.Post(() =>
                {
                    window.BringToFront();
                    if (received.Count > 0)
                    {
                        vm.QueueImport(received);
                    }
                });
                desktop.Exit += (_, _) => Instance.Dispose();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
