using System;
using System.Collections.ObjectModel;
using System.Reactive.Subjects;
using System.Windows.Input;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.ViewModels.Components;

namespace SongLibrary.ViewModels;

public class SongSelectViewModel : ViewModelBase
{
    private ObservableCollection<Song> _songs;
    public ObservableCollection<Song> Songs
    {
        get => _songs;
        set => this.RaiseAndSetIfChanged(ref _songs, value);
    }

    public ModalViewModel Modal { get; }

    public ICommand OpenAddSongModalCommand { get; }
    public ICommand SongClickCommand { get; }

    private Subject<Song> _songSelected;
    public IObservable<Song> SongSelected => _songSelected;

    public SongSelectViewModel()
    {
        _songs = new ObservableCollection<Song>();
        _songSelected = new Subject<Song>();

        Modal = new ModalViewModel();
        InstantiateModalContent();

        OpenAddSongModalCommand = ReactiveCommand.Create(() => Modal.IsVisible = true);
        SongClickCommand = ReactiveCommand.Create((Song song) =>
        {
            _songSelected.OnNext(song);
        });

        // Add some sample songs
        Songs.Add(new Song { Title = "Song 1", YouTubeUrl = "https://www.youtube.com/embed/SyA-RNC0RXI" });
        Songs.Add(new Song { Title = "Song 2", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" }); Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
        Songs.Add(new Song { Title = "LONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLELONGSONGTITLE", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });
    }

    private void InstantiateModalContent()
    {
        var addSongVM = new AddSongModalViewModel();
        addSongVM.ConfirmCommand = ReactiveCommand.Create(() =>
        {
            Songs.Add(new Song
            {
                Title = addSongVM.Title,
                Artist = addSongVM.Artist
            });
            Modal.IsVisible = false;
        });

        addSongVM.CancelCommand = ReactiveCommand.Create(() =>
        {
            Modal.IsVisible = false;
        });

        Modal.Content = addSongVM;
    }
}