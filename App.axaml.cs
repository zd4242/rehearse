using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SongLibrary.Services;
using SongLibrary.Services.Contracts;
using SongLibrary.ViewModels;
using SongLibrary.Views;
using SongLibrary.ViewModels.Components;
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
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<ILoggingService, ConsoleLoggingService>();
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<IModalService, ModalService>();

        // Register ViewModels
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<SongSelectViewModel>();
        services.AddTransient<SongDetailViewModel>();
        services.AddTransient<AddSongModalViewModel>();
        services.AddSingleton<NotificationOverlayViewModel>();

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