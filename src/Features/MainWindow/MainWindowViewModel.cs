using System.Diagnostics;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Modals.Base;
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
    [Reactive] public ModalViewModel ModalViewModel { get; set; }
    [Reactive] private bool SongDetailViewModelLoaded { get; set; }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly Func<SongDetailViewModel> _songDetailViewModelFactory;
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
        _loggingService = loggingService;
        _songDetailViewModelFactory = songDetailViewModelFactory;
        
        NotificationOverlay = notificationOverlay;
        CurrentPage = _songSelectViewModel;

        Observable.Start(LoadSongDetailViewModel, RxApp.TaskpoolScheduler);

        ModalViewModel = new ModalViewModel();

        _songSelectViewModel.SongSelected.Subscribe(async (song) => await LoadSong(song))
            .DisposeWith(Disposables);

        modalService.ShowModalObservable.Subscribe(vm =>
        {
            ModalViewModel.Content = vm;
            ModalViewModel.IsVisible = true;
        }).DisposeWith(Disposables);

        modalService.CloseModalObservable.Subscribe(_ =>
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
        var sw = Stopwatch.StartNew();
        Debug.WriteLine($"[Nav] LoadSong start — thread {Environment.CurrentManagedThreadId}");

        if (!SongDetailViewModelLoaded)
        {
            Debug.WriteLine("[Nav] Waiting for SongDetailViewModel...");
            await this.WhenAnyValue(vm => vm.SongDetailViewModelLoaded)
                .ObserveOn(RxApp.TaskpoolScheduler)
                .Where(x => x)
                .FirstAsync();
            Debug.WriteLine($"[Nav] VM ready after {sw.ElapsedMilliseconds}ms — thread {Environment.CurrentManagedThreadId}");
        }

        Debug.WriteLine($"[Nav] Calling LoadSong at {sw.ElapsedMilliseconds}ms — thread {Environment.CurrentManagedThreadId}");
        _songDetailViewModel?.LoadSong(song);
        Debug.WriteLine($"[Nav] LoadSong done at {sw.ElapsedMilliseconds}ms");

        CurrentPage = _songDetailViewModel;
        Debug.WriteLine($"[Nav] CurrentPage set at {sw.ElapsedMilliseconds}ms");
    }
}