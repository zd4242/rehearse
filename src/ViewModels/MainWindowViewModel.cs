using System.Reactive.Disposables;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using SongLibrary.ViewModels.Components;
using SongLibrary.ViewModels.Components.Modals;

namespace SongLibrary.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    public NotificationOverlayViewModel NotificationOverlay { get; }

    [Reactive] public ViewModelBase? CurrentPage { get; set; }
    [Reactive] public ModalViewModel ModalViewModel { get; set; }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly Func<SongDetailViewModel> _songDetailViewModelFactory;
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;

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

        ModalViewModel = new ModalViewModel();

        _songSelectViewModel.SongSelected.Subscribe(LoadSong).DisposeWith(Disposables);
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

    private void LoadSong(Song song)
    {
        var songDetailVM = _songDetailViewModelFactory();

        songDetailVM.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _songSelectViewModel;
            songDetailVM.Dispose();
        }).DisposeWith(Disposables);

        songDetailVM.LoadSong(song);
        CurrentPage = songDetailVM;
    }
}