using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.ViewModels.Components;
using System;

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

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly IServiceProvider _serviceProvider;

    public MainWindowViewModel(SongSelectViewModel songSelectViewModel, IServiceProvider serviceProvider,
        NotificationOverlayViewModel notificationOverlay)
    {
        _songSelectViewModel = songSelectViewModel;
        _serviceProvider = serviceProvider;
        
        NotificationOverlay = notificationOverlay;
        CurrentPage = _songSelectViewModel;

        Disposables.Add(_songSelectViewModel.SongSelected.Subscribe(LoadSong));
    }

    private void LoadSong(Song song)
    {
        var songDetailVM = _serviceProvider.GetRequiredService<SongDetailViewModel>();

        // Subscribe to the back navigation before loading the song
        Disposables.Add(songDetailVM.NavigateBack.Subscribe(_ =>
        {
            CurrentPage = _songSelectViewModel;
        }));

        songDetailVM.LoadSong(song);
        CurrentPage = songDetailVM;
    }
}
