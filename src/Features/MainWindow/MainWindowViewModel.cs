using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Components.Modals;
using SongLibrary.Components.Notifications;
using SongLibrary.Core;
using SongLibrary.Features.Components.Modals;
using SongLibrary.Features.Components.Notifications;
using SongLibrary.Features.SongDetail;
using SongLibrary.Features.SongSelect;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Features.MainWindow;

public class MainWindowViewModel : ViewModelBase
{
    public NotificationOverlayViewModel NotificationOverlay { get; }

    [Reactive] public ViewModelBase? CurrentPage { get; set; }
    [Reactive] public ModalViewModel ModalViewModel { get; set; }
    [Reactive] private bool SongDetailViewModelLoaded { get; set; }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly Func<SongDetailViewModel> _songDetailViewModelFactory;
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;

    private SongDetailViewModel? _songDetailViewModel;

    public MainWindowViewModel(
        Func<SongSelectViewModel> songSelectViewModelFactory,
        Func<SongDetailViewModel> songDetailViewModelFactory,
        NotificationOverlayViewModel notificationOverlay,
        IModalService modalService,
        ILoggingService loggingService)
    {
        _songSelectViewModel = songSelectViewModelFactory();
        _modalService = modalService;
        _loggingService = loggingService;
        _songDetailViewModelFactory = songDetailViewModelFactory;
        NotificationOverlay = notificationOverlay;
        CurrentPage = _songSelectViewModel;

        Observable.Start(LoadSongDetailViewModel, RxApp.TaskpoolScheduler);

        ModalViewModel = new ModalViewModel();

        _songSelectViewModel.SongSelected.Subscribe(async (song) => await LoadSong(song))
            .DisposeWith(Disposables);

        _modalService.ShowModalObservable.Subscribe(vm =>
        {
            ModalViewModel.Content = vm;
            ModalViewModel.IsVisible = true;
        }).DisposeWith(Disposables);

        _modalService.CloseModalObservable.Subscribe(_ =>
        {
            ModalViewModel.Content = null;
            ModalViewModel.IsVisible = false;
        }).DisposeWith(Disposables);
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
        // wait for vm to be loaded if needed
        if (!SongDetailViewModelLoaded)
        {
            await this.WhenAnyValue(vm => vm.SongDetailViewModelLoaded)
                .ObserveOn(RxApp.TaskpoolScheduler)
                .Where(x => x)
                .FirstAsync();
        }

        _songDetailViewModel?.LoadSong(song);
        CurrentPage = _songDetailViewModel;
    }
}