using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using SongLibrary.ViewModels.Components;

namespace SongLibrary.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    public NotificationOverlayViewModel NotificationOverlay { get; }

    private ViewModelBase? _currentPage;
    public ViewModelBase? CurrentPage
    {
        get { return _currentPage; }
        private set { this.RaiseAndSetIfChanged(ref _currentPage, value); }
    }

    private ModalViewModel _modalViewModel;
    public ModalViewModel ModalViewModel
    {
        get => _modalViewModel;
        private set => this.RaiseAndSetIfChanged(ref _modalViewModel, value);
    }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly IServiceProvider _serviceProvider;
    private readonly IModalService _modalService;

    public MainWindowViewModel(SongSelectViewModel songSelectViewModel, IServiceProvider serviceProvider,
        NotificationOverlayViewModel notificationOverlay, IModalService modalService)
    {
        _songSelectViewModel = songSelectViewModel;
        _serviceProvider = serviceProvider;
        _modalService = modalService;

        NotificationOverlay = notificationOverlay;
        CurrentPage = _songSelectViewModel;

        _modalViewModel = new ModalViewModel();

        Disposables.Add(_songSelectViewModel.SongSelected.Subscribe(LoadSong));
        Disposables.Add(_modalService.ShowModalObservable.Subscribe(vm =>
        {
            _modalViewModel.Content = vm;
            _modalViewModel.IsVisible = true;
        }));
        Disposables.Add(_modalService.CloseModalObservable.Subscribe(_ =>
        {
            _modalViewModel.Content = null;
            _modalViewModel.IsVisible = false;
        }));
    }

    private void LoadSong(Song song)
    {
        var songDetailVM = _serviceProvider.GetRequiredService<SongDetailViewModel>();

        Disposables.Add(songDetailVM.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _songSelectViewModel;
        }));

        songDetailVM.LoadSong(song);
        CurrentPage = songDetailVM;
    }
}