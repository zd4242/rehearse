using System.Reactive.Linq;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using WebViewControl;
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
using Rehearse.Services.MobileSync;
using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Contracts;
using MainWindow = Rehearse.Features.MainWindow.MainWindow;
using Rehearse.Features.Shared.MediaControls;
using Rehearse.Features.Shared.Modals.TablatureExtraction;
using Rehearse.Features.SongDetail.Tabs.LocalVideoPlayer;
using Rehearse.Features.SongSelect.Components.BulkTagEditModal;
using Rehearse.Features.Settings;
using Avalonia.Styling;
using Avalonia.Threading;
using ReactiveUI;
using Rehearse.Enums;
using Rehearse.Features.Settings.Updates;

namespace Rehearse;

public partial class App : Application
{
    private IServiceProvider? _serviceProvider;

    public override void Initialize()
    {
        WebView.Settings.AddCommandLineSwitch("autoplay-policy", "no-user-gesture-required");
        AvaloniaXamlLoader.Load(this);
        ConfigureServices();
    }

    private void ConfigureServices()
    {
        var services = new ServiceCollection();

        // Register services
        services.AddSingleton(AppDataPaths.Default);
        services.AddSingleton<ISettingsService, JsonSettingsService>();
        services.AddSingleton<ISongStateService, JsonSongStateService>();
        services.AddSingleton<ISongDataService, JsonSongDataService>();
        services.AddSingleton<IImageStorageService, FileImageStorageService>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<ILoggingService, FileLoggingService>();
        services.AddSingleton<IFfmpegPathService, FfmpegPathService>();
        services.AddSingleton<IAppUpdateService, AppUpdateService>();
        services.AddSingleton<AppUpdateViewModel>();
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<IModalService, ModalService>();
        services.AddSingleton<IAudioPlaybackService, AudioPlaybackService>();
        services.AddSingleton<ITagManagementService, TagManagementService>();
        services.AddSingleton<IYouTubeVideoDownloaderService, YouTubeVideoDownloaderService>();
        services.AddSingleton<IHotkeyService, HotkeyService>();
        services.AddSingleton<IMpvLibraryService, MpvLibraryService>();
        services.AddSingleton<IVideoStoryboardService, VideoStoryboardService>();
        services.AddSingleton<IVideoWaveformService, LocalVideoWaveformProvider>();
        services.AddSingleton<IVideoThumbnailService, LocalVideoThumbnailProvider>();
        services.AddSingleton<IVideoProbeService, VideoProbeService>();
        services.AddSingleton<IVideoStorageService, FileVideoStorageService>();
        services.AddSingleton<IStorageAnalysisService, StorageAnalysisService>();
        services.AddSingleton<IVideoOptimizationService, VideoOptimizationService>();
        services.AddSingleton<IFilePickerService, FilePickerService>();
        services.AddSingleton<IMediaLinkService, MediaLinkService>();
        services.AddSingleton<IMobileSyncServer>(sp =>
            new LanSyncServer(
                sp.GetRequiredService<AppDataPaths>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<ILoggingService>()));

        // Tablature extraction
        services.AddSingleton<StaffCombRegionDetector>();
        services.AddSingleton<ITablatureRegionDetector>(sp => sp.GetRequiredService<StaffCombRegionDetector>());
        services.AddSingleton<ITablatureLineExtractor, StaticSwappingLineExtractor>();
        services.AddSingleton<IVideoFrameStreamReader, FfmpegFrameStreamReader>();
        services.AddSingleton<ITablatureVideoSourceResolver, TablatureVideoSourceResolver>();
        services.AddSingleton<TemporalPlayheadCleaner>();
        services.AddSingleton<TablatureHorizontalOverlapMerger>();
        services.AddSingleton<TablatureDeduplicator>();
        services.AddSingleton<TablaturePageStitcher>();
        services.AddSingleton<ITablatureBitmapFactory, AvaloniaTablatureBitmapFactory>();
        services.AddSingleton<ITablatureExtractionPipeline, TablatureExtractionPipeline>();

        // Register ViewModels
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<SongSelectViewModel>();
        services.AddTransient<Func<SongSelectViewModel>>(sp => sp.GetRequiredService<SongSelectViewModel>);
        services.AddTransient<SongDetailViewModel>();
        services.AddTransient<Func<SongDetailViewModel>>(sp => sp.GetRequiredService<SongDetailViewModel>);
        services.AddTransient<AddSongModalViewModel>();
        services.AddSingleton<NotificationOverlayViewModel>();
        services.AddTransient<TablatureDisplayViewModel>();
        services.AddTransient<Func<TablatureDisplayViewModel>>(sp => sp.GetRequiredService<TablatureDisplayViewModel>);
        services.AddTransient<YouTubeVideoPlayerViewModel>();
        services.AddTransient<Func<YouTubeVideoPlayerViewModel>>(sp => sp.GetRequiredService<YouTubeVideoPlayerViewModel>);
        services.AddTransient<LocalVideoPlayerViewModel>();
        services.AddTransient<Func<LocalVideoPlayerViewModel>>(sp => sp.GetRequiredService<LocalVideoPlayerViewModel>);
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<Func<SettingsViewModel>>(sp => sp.GetRequiredService<SettingsViewModel>);
        services.AddTransient<HomeTabViewModel>();

        services.AddTransient<Func<IObserver<MediaBase>, HomeTabViewModel>>(sp =>
            observer => ActivatorUtilities.CreateInstance<HomeTabViewModel>(sp, observer));

        services.AddSingleton<MediaControlsFactory>(sp =>
            (player, loopingManager, onSave) =>
                ActivatorUtilities.CreateInstance<MediaControlsViewModel>(sp, player, loopingManager, onSave));

        services.AddSingleton<BulkTagEditModalFactory>(sp =>
            (songs) => ActivatorUtilities.CreateInstance<BulkTagEditModalViewModel>(sp, songs));

        services.AddSingleton<TablatureExtractionModalFactory>(sp =>
            (song, initialVideo, initialDestination, onSaveAsync) =>
                new TablatureExtractionModalViewModel(
                    song,
                    initialVideo,
                    initialDestination,
                    onSaveAsync,
                    sp.GetRequiredService<ITablatureVideoSourceResolver>(),
                    sp.GetRequiredService<ITablatureExtractionPipeline>(),
                    sp.GetRequiredService<ITablatureBitmapFactory>(),
                    sp.GetRequiredService<IModalService>(),
                    sp.GetRequiredService<ILoggingService>(),
                    sp.GetRequiredService<INotificationService>()));

        _serviceProvider = services.BuildServiceProvider();

        InstallGlobalExceptionHandlers(
            _serviceProvider.GetRequiredService<ILoggingService>(),
            _serviceProvider.GetRequiredService<INotificationService>());

        // Instantiate to trigger libmpv preload in the background
        _serviceProvider.GetRequiredService<IMpvLibraryService>();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                var settingsService = _serviceProvider!.GetRequiredService<ISettingsService>();
                settingsService.LoadAsync().GetAwaiter().GetResult();
                ApplyTheme(settingsService.Current.Theme);

                var songStateService = _serviceProvider!.GetRequiredService<ISongStateService>();
                songStateService.LoadAsync().GetAwaiter().GetResult();

                settingsService.SettingsChanged
                    .Select(s => s.Theme)
                    .DistinctUntilChanged()
                    .Subscribe(theme => Dispatcher.UIThread.Post(() => ApplyTheme(theme)));

                var mainWindowViewModel = _serviceProvider!.GetRequiredService<MainWindowViewModel>();
                desktop.MainWindow = new MainWindow(_serviceProvider!.GetRequiredService<IModalService>())
                {
                    DataContext = mainWindowViewModel,
                };

                desktop.ShutdownRequested += (_, _) => mainWindowViewModel.FlushPendingSongState();

                // Once everything is saved, copy the data aside if a downloaded update is waiting to be installed.
                desktop.Exit += (_, _) =>
                {
                    _serviceProvider!.GetRequiredService<IMobileSyncServer>().Dispose();
                    mainWindowViewModel.AppUpdate.PrepareForExit();
                };
                mainWindowViewModel.AppUpdate.RestartRequested.Subscribe(_ => desktop.MainWindow.Close());
                Program.Primary?.Listen(() => Dispatcher.UIThread.Post(() => BringToFront(desktop.MainWindow)));

                // Register hotkey service
                if (_serviceProvider!.GetRequiredService<IHotkeyService>() is HotkeyService concreteHotkeyService)
                {
                    concreteHotkeyService.SetTopLevel(desktop.MainWindow);
                }

                desktop.MainWindow.Opened += (_, _) =>
                {
                    StartupWarmup.Start(_serviceProvider!);
                    mainWindowViewModel.AppUpdate.Start();
                    if (settingsService.Current.MobileSyncAutoStart)
                        _serviceProvider!.GetRequiredService<IMobileSyncServer>().Start(enablePairing: false);
                };
            }
            catch (Exception ex)
            {
                var logPath = _serviceProvider!.GetRequiredService<AppDataPaths>().StartupErrorLogPath;
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(logPath)!);
                System.IO.File.WriteAllText(logPath, ex.ToString());
                throw;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Last-resort handlers so an unexpected failure is logged and reported instead of terminating
    /// the app. Expected failures should still be caught where they can be reported meaningfully.
    /// </summary>
    private static void InstallGlobalExceptionHandlers(ILoggingService loggingService, INotificationService notificationService)
    {
        // Exceptions from ReactiveCommands without a ThrownExceptions subscriber and from OAPH sources.
        RxApp.DefaultExceptionHandler = System.Reactive.Observer.Create<Exception>(ex =>
            notificationService.ShowError($"Something went wrong: {ex.Message}", ex));

        // Exceptions escaping async void methods and other dispatcher callbacks.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            notificationService.ShowError($"Something went wrong: {e.Exception.Message}", e.Exception);
            e.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            loggingService.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
    }

    private static void BringToFront(Window? window)
    {
        if (window is null)
            return;

        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        window.Activate();
    }

    private static void ApplyTheme(AppTheme theme)
    {
        Application.Current!.RequestedThemeVariant = theme == AppTheme.Dark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
    }
}