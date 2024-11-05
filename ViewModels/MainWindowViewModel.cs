using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using SongLibrary.Models;
using System;

namespace SongLibrary.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    private ViewModelBase? _currentPage;
    public ViewModelBase? CurrentPage
    {
        get { return _currentPage; }
        private set { this.RaiseAndSetIfChanged(ref _currentPage, value); }
    }

    private readonly SongSelectViewModel _songSelectViewModel;
    private readonly IServiceProvider _serviceProvider;

    public MainWindowViewModel(SongSelectViewModel songSelectViewModel, IServiceProvider serviceProvider)
    {
        _songSelectViewModel = songSelectViewModel;
        _serviceProvider = serviceProvider;
        CurrentPage = _songSelectViewModel;

        Disposables.Add(_songSelectViewModel.SongSelected.Subscribe(LoadSong));

        // _videoController = new YouTubePlayerController(webView);
        // _videoController.SetAddress("https://www.youtube.com/embed/SyA-RNC0RXI");
        // // _videoController.SetAddress("https://www.youtube.com/embed/SyA-RNC0RXI?autoplay=1&mute=1");
        // // _ = _videoController.PauseAndUnmuteAsync();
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

    // private void SongListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    // {
    //     if (sender is ListBox songListBox && songListBox.SelectedItem is Song selectedSong)
    //     {
    //         if (selectedSong.YouTubeUrl != null)
    //         {
    //             _videoController.SetAddress(selectedSong.YouTubeUrl);
    //         }

    //         // LoadYouTubeVideo(selectedSong.YouTubeUrl);
    //         // Update other parts of the UI with the selected song data
    //     }
    // }
}
