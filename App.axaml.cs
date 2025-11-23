using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Rehearse.Features.MainWindow;
using Rehearse.Features.Shared.Notifications;
using Rehearse.Features.SongDetail;
using Rehearse.Features.SongDetail.Tabs.HomeTab;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;
using Rehearse.Features.SongDetail.Tabs.YouTubeVideoPlayer;
using Rehearse.Features.SongSelect;
using Rehearse.Features.SongSelect.Components.AddSongModal;
using Rehearse.Models.Media;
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
        services.AddSingleton<IYouTubeVideoDownloaderService, YouTubeVideoDownloaderService>();
        services.AddSingleton<IHotkeyService, HotkeyService>();

        // Register ViewModels
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<SongSelectViewModel>();
        services.AddTransient<Func<SongSelectViewModel>>(sp => sp.GetRequiredService<SongSelectViewModel>);
        services.AddTransient<SongDetailViewModel>();
        services.AddTransient<Func<SongDetailViewModel>>(sp => sp.GetRequiredService<SongDetailViewModel>);
        services.AddTransient<AddSongModalViewModel>();
        services.AddSingleton<NotificationOverlayViewModel>();

        services.AddTransient<TablatureDisplayViewModel>();
        services.AddTransient<YouTubeVideoPlayerViewModel>();
        services.AddTransient<Func<TablatureDisplayViewModel>>(sp => sp.GetRequiredService<TablatureDisplayViewModel>);
        services.AddTransient<Func<YouTubeVideoPlayerViewModel>>(sp => sp.GetRequiredService<YouTubeVideoPlayerViewModel>);
        services.AddTransient<HomeTabViewModel>();
        services.AddTransient<Func<IObserver<SongMediaBase>, HomeTabViewModel>>(sp => observer => new HomeTabViewModel(observer));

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

            // Register hotkey service
            if (_serviceProvider?.GetRequiredService<IHotkeyService>() is HotkeyService concreteHotkeyService)
            {
                concreteHotkeyService.SetTopLevel(desktop.MainWindow);
            }

            // Add global keydown handler here
            // desktop.MainWindow.AddHandler(InputElement.KeyDownEvent, (s, e) =>
            // {
            //     if (e.Key != Key.Escape)
            //         return;

            //     var modalService = _serviceProvider?.GetRequiredService<IModalService>();

            //     if (modalService?.IsModalOpen != true)
            //         return;

            //     modalService.CloseModal();
            //     e.Handled = true; // Prevent further processing of the event

            // }, RoutingStrategies.Tunnel);  // Use Tunneling to ensure the event is handled first
        }

        base.OnFrameworkInitializationCompleted();
    }
}