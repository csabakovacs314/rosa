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
            var window = new MainWindow();
            var vm = new MainViewModel(repo, window);
            window.DataContext = vm;
            desktop.MainWindow = window;
            vm.Load();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
