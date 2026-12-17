using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Settings;
using Rehearse.Features.Shared.Modals.MobileSync;
using Rehearse.Features.Shared.Notifications;
using Rehearse.Features.SongDetail;
using Rehearse.Features.SongSelect;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.MainWindow;

public class MainWindowViewModel : ViewModelBase
{
    private const double ZoomStep = 0.1;
    private const double ZoomMin = 0.5;
    private const double ZoomMax = 3.0;

    public NotificationOverlayViewModel NotificationOverlay { get; }
    public AppUpdateViewModel AppUpdate { get; }

    [Reactive] public ViewModelBase? CurrentPage { get; set; }
    [Reactive] public SettingsViewModel? SettingsPage { get; private set; }
    [ObservableAsProperty] public bool IsSettingsOpen { get; }
    [Reactive] private bool SongDetailViewModelLoaded { get; set; }
    [Reactive] public double UiScale { get; private set; }
    [Reactive] public string ZoomText { get; private set; } = "100%";

    private readonly ISettingsService _settingsService;
    private readonly ISongStateService _songStateService;
    private readonly ISongDataService _songDataService;
    private readonly IModalService _modalService;
    private readonly IMobileSyncServer _mobileSyncServer;
    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly Func<SongDetailViewModel> _songDetailViewModelFactory;
    private readonly Func<SettingsViewModel> _settingsViewModelFactory;
    private readonly ILoggingService _loggingService;

    private SongDetailViewModel? _songDetailViewModel;
    private Guid? _releasedOpenSongId;
    private readonly SerialDisposable _loadSongWaiter = new();
    private readonly SerialDisposable _songDetailNavigateBack = new();
    private readonly SerialDisposable _settingsNavigateBack = new();
    private readonly SerialDisposable _settingsOpenSong = new();

    public ICommand OpenSettingsCommand { get; }
    public ICommand OpenMobileSyncCommand { get; }
    public ReactiveCommand<Unit, Unit> ZoomInCommand { get; }
    public ReactiveCommand<Unit, Unit> ZoomOutCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetZoomCommand { get; }

    // Loads run one at a time: a selection made while a song is still loading is ignored.
    private ReactiveCommand<Song, Unit> LoadSongCommand { get; }

    public MainWindowViewModel(
        Func<SongSelectViewModel> songSelectViewModelFactory,
        Func<SongDetailViewModel> songDetailViewModelFactory,
        Func<SettingsViewModel> settingsViewModelFactory,
        NotificationOverlayViewModel notificationOverlay,
        AppUpdateViewModel appUpdate,
        ISettingsService settingsService,
        ISongStateService songStateService,
        ISongDataService songDataService,
        IModalService modalService,
        IMobileSyncServer mobileSyncServer,
        ILoggingService loggingService)
    {
        _settingsService = settingsService;
        _songStateService = songStateService;
        _songDataService = songDataService;
        _modalService = modalService;
        _mobileSyncServer = mobileSyncServer;
        _songSelectViewModel = songSelectViewModelFactory();
        _loggingService = loggingService;
        _songDetailViewModelFactory = songDetailViewModelFactory;
        _settingsViewModelFactory = settingsViewModelFactory;

        NotificationOverlay = notificationOverlay;
        AppUpdate = appUpdate;
        CurrentPage = _songSelectViewModel;

        _loadSongWaiter.DisposeWith(Disposables);
        _songDetailNavigateBack.DisposeWith(Disposables);
        _settingsNavigateBack.DisposeWith(Disposables);
        _settingsOpenSong.DisposeWith(Disposables);

        ApplyScale(settingsService.Current.UiScale);

        settingsService.SettingsChanged
            .Select(s => s.UiScale)
            .DistinctUntilChanged()
            .Subscribe(ApplyScale)
            .DisposeWith(Disposables);

        _ = Observable.Start(LoadSongDetailViewModel, RxApp.TaskpoolScheduler);

        LoadSongCommand = ReactiveCommand.CreateFromTask<Song>(LoadSong);
        _songSelectViewModel.SongSelected
            .InvokeCommand(LoadSongCommand)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SettingsPage)
            .Select(settings => settings != null)
            .ToPropertyEx(this, x => x.IsSettingsOpen, scheduler: ImmediateScheduler.Instance)
            .DisposeWith(Disposables);

        var canOpenSettings = this.WhenAnyValue(x => x.IsSettingsOpen)
            .CombineLatest(modalService.IsModalOpenObservable, (isSettingsOpen, isModalOpen) => !isSettingsOpen && !isModalOpen);

        OpenSettingsCommand = ReactiveCommand.Create(OpenSettings, canOpenSettings);

        var canOpenMobileSync = modalService.IsModalOpenObservable.Select(isModalOpen => !isModalOpen);
        OpenMobileSyncCommand = ReactiveCommand.Create(OpenMobileSync, canOpenMobileSync);

        var canZoomIn = this.WhenAnyValue(x => x.UiScale).Select(s => s < ZoomMax);
        var canZoomOut = this.WhenAnyValue(x => x.UiScale).Select(s => s > ZoomMin);
        var canReset = this.WhenAnyValue(x => x.UiScale).Select(s => Math.Abs(s - 1.0) > 0.001);

        ZoomInCommand = ReactiveCommand.Create(() => AdjustZoom(+ZoomStep), canZoomIn);
        ZoomOutCommand = ReactiveCommand.Create(() => AdjustZoom(-ZoomStep), canZoomOut);
        ResetZoomCommand = ReactiveCommand.Create(() => _settingsService.Update(s => s.UiScale = 1.0), canReset);
    }

    private void OpenMobileSync()
    {
        var modalVm = new MobileSyncModalViewModel(_mobileSyncServer, _settingsService, _modalService);
        _modalService.ShowModal(modalVm);
    }

    private void AdjustZoom(double delta)
    {
        var next = Math.Clamp(Math.Round(UiScale + delta, 1), ZoomMin, ZoomMax);
        _settingsService.Update(s => s.UiScale = next);
    }

    private void ApplyScale(double scale)
    {
        UiScale = scale;
        ZoomText = $"{Math.Round(scale * 100):0}%";
    }

    private void OpenSettings()
    {
        SettingsPage?.Dispose();
        _releasedOpenSongId = null;

        var settings = _settingsViewModelFactory();
        settings.PrepareForSongModificationAsync = ReleaseOpenSongIfMatchesAsync;

        _settingsNavigateBack.Disposable = settings.NavigateBack.Subscribe(_ =>
        {
            CloseSettingsAndRestoreIfNeeded(settings);
        });

        _settingsOpenSong.Disposable = settings.OpenSongRequested.Subscribe(song =>
        {
            _releasedOpenSongId = null;
            SettingsPage = null;
            settings.Dispose();
            _ = LoadSong(song);
        });

        SettingsPage = settings;
    }

    private void CloseSettingsAndRestoreIfNeeded(SettingsViewModel settings)
    {
        SettingsPage = null;
        settings.Dispose();

        if (_releasedOpenSongId is not { } songId)
            return;

        _releasedOpenSongId = null;
        var updatedSong = _songDataService.GetCachedSongs().FirstOrDefault(s => s.Id == songId);
        if (updatedSong != null)
            _ = LoadSong(updatedSong);
    }

    private async Task ReleaseOpenSongIfMatchesAsync(Guid songId)
    {
        if (CurrentPage != _songDetailViewModel || _songDetailViewModel?.CurrentSongId != songId)
            return;

        _releasedOpenSongId = songId;
        _songDetailViewModel.CaptureCurrentState();
        await _songStateService.FlushAsync();

        var detailToRelease = _songDetailViewModel;
        CurrentPage = _songSelectViewModel;
        SongDetailViewModelLoaded = false;

        await detailToRelease.ReleaseVideoPlayersAsync();
        detailToRelease.Dispose();

        _ = Observable.Start(LoadSongDetailViewModel, RxApp.TaskpoolScheduler);
    }

    private void LoadSongDetailViewModel()
    {
        _songDetailViewModel = _songDetailViewModelFactory();
        _songDetailNavigateBack.Disposable = _songDetailViewModel.NavigateBack.Subscribe(_ =>
        {
            _songSelectViewModel.ApplySort(); // If `LastPracticed` changed, need to resort list
            CurrentPage = _songSelectViewModel;

            // reset
            _songDetailViewModel.Dispose();
            SongDetailViewModelLoaded = false;
            LoadSongDetailViewModel();
        });

        SongDetailViewModelLoaded = true;
    }

    private async Task LoadSong(Song song)
    {
        if (!SongDetailViewModelLoaded)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _loadSongWaiter.Disposable = this.WhenAnyValue(vm => vm.SongDetailViewModelLoaded)
                .ObserveOn(RxApp.TaskpoolScheduler)
                .Where(x => x)
                .Subscribe(_ => tcs.TrySetResult(true));
            await tcs.Task;
            _loadSongWaiter.Disposable = Disposable.Empty;
        }

        _songDetailViewModel?.LoadSong(song);
        CurrentPage = _songDetailViewModel;
    }

    public void FlushPendingSongState()
    {
        if (CurrentPage == _songDetailViewModel)
            _songDetailViewModel?.CaptureCurrentState();

        _songStateService.FlushSynchronously();
    }
}
