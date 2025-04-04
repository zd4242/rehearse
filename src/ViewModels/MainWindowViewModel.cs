using System.Reactive.Disposables;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using SongLibrary.ViewModels.Components;

namespace SongLibrary.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    public NotificationOverlayViewModel NotificationOverlay { get; }

    [Reactive] public ViewModelBase? CurrentPage { get; set; }
    [Reactive] public ModalViewModel ModalViewModel { get; set; }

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
        var songDetailVM = _serviceProvider.GetRequiredService<SongDetailViewModel>();

        songDetailVM.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _songSelectViewModel;
            songDetailVM.Dispose();
        }).DisposeWith(Disposables);

        songDetailVM.LoadSong(song);
        CurrentPage = songDetailVM;
    }
}