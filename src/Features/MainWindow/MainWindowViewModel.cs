using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Settings;
using Rehearse.Features.Shared.Notifications;
using Rehearse.Features.SongDetail;
using Rehearse.Features.SongSelect;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.MainWindow;

public class MainWindowViewModel : ViewModelBase
{
    public NotificationOverlayViewModel NotificationOverlay { get; }

    [Reactive] public ViewModelBase? CurrentPage { get; set; }
    [Reactive] private bool SongDetailViewModelLoaded { get; set; }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly Func<SongDetailViewModel> _songDetailViewModelFactory;
    private readonly Func<SettingsViewModel> _settingsViewModelFactory;
    private readonly ILoggingService _loggingService;

    private SongDetailViewModel? _songDetailViewModel;
    private SettingsViewModel? _settingsViewModel;
    private ViewModelBase? _previousPage;
    private readonly SerialDisposable _loadSongWaiter = new();

    public ICommand OpenSettingsCommand { get; }

    public MainWindowViewModel(
        Func<SongSelectViewModel> songSelectViewModelFactory,
        Func<SongDetailViewModel> songDetailViewModelFactory,
        Func<SettingsViewModel> settingsViewModelFactory,
        NotificationOverlayViewModel notificationOverlay,
        ILoggingService loggingService)
    {
        _songSelectViewModel = songSelectViewModelFactory();
        _loggingService = loggingService;
        _songDetailViewModelFactory = songDetailViewModelFactory;
        _settingsViewModelFactory = settingsViewModelFactory;

        NotificationOverlay = notificationOverlay;
        CurrentPage = _songSelectViewModel;

        _loadSongWaiter.DisposeWith(Disposables);

        Observable.Start(LoadSongDetailViewModel, RxApp.TaskpoolScheduler);

        _songSelectViewModel.SongSelected.Subscribe(async (song) => await LoadSong(song))
            .DisposeWith(Disposables);

        var canOpenSettings = this.WhenAnyValue(x => x.CurrentPage)
            .Select(page => page is not SettingsViewModel);

        OpenSettingsCommand = ReactiveCommand.Create(OpenSettings, canOpenSettings);
    }

    private void OpenSettings()
    {
        _previousPage = CurrentPage;

        _settingsViewModel?.Dispose();
        _settingsViewModel = _settingsViewModelFactory();

        _settingsViewModel.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _previousPage ?? _songSelectViewModel;
            _settingsViewModel.Dispose();
            _settingsViewModel = null;
        }).DisposeWith(Disposables);

        CurrentPage = _settingsViewModel;
    }

    private void LoadSongDetailViewModel()
    {
        _songDetailViewModel = _songDetailViewModelFactory();
        _songDetailViewModel.NavigateBack.Subscribe(_ =>
        {
            _songSelectViewModel.ApplySort(); // If `LastPracticed` changed, need to resort list
            CurrentPage = _songSelectViewModel;

            // reset
            _songDetailViewModel.Dispose();
            SongDetailViewModelLoaded = false;
            LoadSongDetailViewModel();
        }).DisposeWith(Disposables);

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
}
