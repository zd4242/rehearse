using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Rehearse.Components.Modals.AddSong;
using Rehearse.Components.Notifications;
using Rehearse.Features.MainWindow;
using Rehearse.Features.SongDetail;
using Rehearse.Features.SongSelect;
using Rehearse.Features.TablatureDisplay;
using Rehearse.Features.VideoPlayer;
using Rehearse.Services;
using Rehearse.Services.Contracts;
using MainWindow = Rehearse.Features.MainWindow.MainWindow;

namespace Rehearse;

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
        services.AddSingleton<IAudioPlaybackService, AudioPlaybackService>();
        services.AddSingleton<ITagManagementService, TagManagementService>();

        // Register ViewModels
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<SongSelectViewModel>();
        services.AddTransient<Func<SongSelectViewModel>>(sp => sp.GetRequiredService<SongSelectViewModel>);
        services.AddTransient<SongDetailViewModel>();
        services.AddTransient<Func<SongDetailViewModel>>(sp => sp.GetRequiredService<SongDetailViewModel>);
        services.AddTransient<AddSongModalViewModel>();
        services.AddSingleton<NotificationOverlayViewModel>();

        services.AddTransient<TablatureDisplayViewModel>();
        services.AddTransient<VideoPlayerViewModel>();
        services.AddTransient<Func<TablatureDisplayViewModel>>(sp => sp.GetRequiredService<TablatureDisplayViewModel>);
        services.AddTransient<Func<VideoPlayerViewModel>>(sp => sp.GetRequiredService<VideoPlayerViewModel>);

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

            // Add global keydown handler here
            desktop.MainWindow.AddHandler(InputElement.KeyDownEvent, (s, e) =>
            {
                if (e.Key != Key.Escape) 
                    return;
                
                var modalService = _serviceProvider?.GetRequiredService<IModalService>();
                
                if (modalService?.IsModalOpen != true)
                    return;
                
                modalService.CloseModal();
                e.Handled = true; // Prevent further processing of the event
                
            }, RoutingStrategies.Tunnel);  // Use Tunneling to ensure the event is handled first
        }

        base.OnFrameworkInitializationCompleted();
    }
}