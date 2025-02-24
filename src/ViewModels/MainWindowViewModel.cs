using LibVLCSharp.Shared;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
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
        CurrentPage = new TestViewModel();

        ModalViewModel = new ModalViewModel();

        Disposables.Add(_songSelectViewModel.SongSelected.Subscribe(async (song) =>
        {
            await LoadSong(song);
        }));

        Disposables.Add(_modalService.ShowModalObservable.Subscribe((Action<object>)(vm =>
        {
            this.ModalViewModel.Content = vm;
            this.ModalViewModel.IsVisible = true;
        })));
        Disposables.Add(_modalService.CloseModalObservable.Subscribe((Action<System.Reactive.Unit>)(_ =>
        {
            this.ModalViewModel.Content = null;
            this.ModalViewModel.IsVisible = false;
        })));
    }

    private async Task LoadSong(Song song)
    {
        var songDetailVM = _serviceProvider.GetRequiredService<SongDetailViewModel>();

        Disposables.Add(songDetailVM.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _songSelectViewModel;
        }));

        await songDetailVM.LoadSong(song);
        CurrentPage = songDetailVM;
    }
}