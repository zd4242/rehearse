using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SongLibrary.ViewModels;
using SongLibrary.Views;

namespace SongLibrary;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
                {
                    DataContext = new MainWindowViewModel(),
                };
        }

        base.OnFrameworkInitializationCompleted();
    }
}