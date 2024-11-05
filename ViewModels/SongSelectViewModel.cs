using System;
using System.Collections.ObjectModel;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using System.Windows.Input;
using ReactiveUI;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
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

    private ModalViewModel _modal;
    public ModalViewModel Modal => _modal;

    public ICommand OpenAddSongModalCommand { get; }
    public ICommand SongClickCommand { get; }

    private Subject<Song> _songSelected;
    public IObservable<Song> SongSelected => _songSelected;

    private ISongDataService _songDataService;
    private readonly IImageStorageService _imageStorageService;

    public SongSelectViewModel(ISongDataService songDataService, IImageStorageService imageStorageService)
    {
        _songDataService = songDataService;
        _imageStorageService = imageStorageService;

        _songs = new ObservableCollection<Song>();
        _songSelected = new Subject<Song>();
        _modal = new ModalViewModel();
        _modal.WhenAnyValue(x => x.IsVisible)
            .Subscribe(visible =>
            {
                if (visible)
                {
                    Modal.Content = CreateAddSongViewModel();
                }
            });

        OpenAddSongModalCommand = ReactiveCommand.Create(() => Modal.IsVisible = true);
        SongClickCommand = ReactiveCommand.Create((Song song) =>
        {
            _songSelected.OnNext(song);
        });

        // Add some sample songs
        // Songs.Add(new Song { Title = "Song 1", YouTubeUrl = "https://www.youtube.com/embed/SyA-RNC0RXI" });
        // Songs.Add(new Song { Title = "Song 2", YouTubeUrl = "https://www.youtube.com/watch?v=bx1Bh8ZvH84" });

        _ = LoadSongsAsync(); // fire and forget
    }

    private async Task LoadSongsAsync()
    {
        try
        {
            Songs = new ObservableCollection<Song>(await _songDataService.LoadSongsAsync());
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading songs: {ex.Message}");
        }
    }

    private async Task SaveSongsAsync()
    {
        try
        {
            await _songDataService.SaveSongsAsync(Songs);
        }
        catch (Exception ex)
        {
            // Handle or log error appropriately
            Console.WriteLine($"Error saving songs: {ex.Message}");
        }
    }

    private AddSongModalViewModel CreateAddSongViewModel()
    {
        var addSongVM = new AddSongModalViewModel();
        addSongVM.CancelCommand = ReactiveCommand.Create(() => Modal.IsVisible = false);
        addSongVM.ConfirmCommand = ReactiveCommand.Create(async () =>
        {
            var newSong = new Song
            {
                Title = addSongVM.Title,
                Artist = addSongVM.Artist
            };

            if (addSongVM.PreviewImage != null)
            {
                var newImageId = Guid.NewGuid();
                await _imageStorageService.SaveImageAsync(addSongVM.PreviewImage, newImageId, "png");
                newSong.ImageIds.Add(newImageId);
            }
            
            Songs.Add(newSong);

            await SaveSongsAsync();

            Modal.IsVisible = false;
        });

        return addSongVM;
    }
}