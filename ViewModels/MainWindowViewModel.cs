using System;
using ReactiveUI;
using SongLibrary.Models;

namespace SongLibrary.ViewModels;

public class MainWindowViewModel : ViewModelBase
{
    private ViewModelBase? _currentPage;
    public ViewModelBase? CurrentPage
    {
        get { return _currentPage; }
        private set { this.RaiseAndSetIfChanged(ref _currentPage, value); }
    }

    private SongSelectViewModel? _songSelectViewModel;

    // public MainWindowViewModel(WebView webView, ListBox songListBox)
    public MainWindowViewModel()
    {
        _songSelectViewModel = new SongSelectViewModel();
        CurrentPage = _songSelectViewModel;
        
        _ = _songSelectViewModel.SongSelected.Subscribe(LoadSong);

        // d.Add(_songSelectViewModel.SongSelected.Subscribe(LoadSong));

        // songListBox.SelectionChanged += SongListBox_SelectionChanged;
        // // songListBox.ItemsSource = Songs;

        // _videoController = new YouTubePlayerController(webView);
        // _videoController.SetAddress("https://www.youtube.com/embed/SyA-RNC0RXI");
        // // _videoController.SetAddress("https://www.youtube.com/embed/SyA-RNC0RXI?autoplay=1&mute=1");
        // // _ = _videoController.PauseAndUnmuteAsync();

        // // Add some sample songs with YouTube URLs
        // Songs.Add(new Song { Title = "Song 1", YouTubeUrl = "https://www.youtube.com/embed/SyA-RNC0RXI" });
        // Songs.Add(new Song { Title = "Song 2", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
    }

    private void LoadSong(Song song)
    {
        CurrentPage = new SongDetailViewModel();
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
