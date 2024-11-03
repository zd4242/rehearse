using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SongLibrary.ViewModels;
using SongLibrary.Views;
using SongLibrary.Services;
using SongLibrary.Services.Contracts;
using System;

namespace SongLibrary;

public partial class App : Application
{
    private IServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ConfigureServices();
    }

    private void ConfigureServices()
    {
        var services = new ServiceCollection();

        // Register services
        services.AddSingleton<ISongDataService, JsonSongDataService>();
        services.AddSingleton<IImageStorageService, FileImageStorageService>();

        // Register ViewModels
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<SongSelectViewModel>();
        services.AddTransient<SongDetailViewModel>();
        services.AddTransient<AddSongModalViewModel>();

        _serviceProvider = services.BuildServiceProvider();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = _serviceProvider?.GetRequiredService<MainWindowViewModel>(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}