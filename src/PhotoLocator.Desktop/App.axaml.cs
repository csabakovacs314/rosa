using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop.ViewModels;
using PhotoLocator.Desktop.Views;

namespace PhotoLocator.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var repo = new PhotoRepository(AppPaths.DatabasePath);
            var settings = AppSettings.Load();
            var window = new MainWindow();
            window.ApplySettings(settings);
            var vm = new MainViewModel(repo, window);
            window.DataContext = vm;
            desktop.MainWindow = window;
            vm.Load();
            vm.SelectFilter(settings.Filter);
            if (settings.MapView && vm.LibraryCount > 0)
            {
                vm.ShowMapCommand.Execute(null);
            }

            // Files or folders given on the command line (drag onto the exe, "Open with", Send to) are added
            var paths = (desktop.Args ?? Array.Empty<string>()).Where(a => File.Exists(a) || Directory.Exists(a)).ToList();
            if (paths.Count > 0)
            {
                window.Opened += (_, _) => vm.ImportPathsCommand.Execute(paths);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
