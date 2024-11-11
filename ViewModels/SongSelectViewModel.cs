using System;
using System.Collections.ObjectModel;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using System.Windows.Input;
using SongLibrary.Models;
using SongLibrary.Services.Contracts;
using SongLibrary.ViewModels.Components;
using ReactiveUI;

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

    // Commands
    public ICommand OpenAddSongModalCommand { get; }
    public ICommand SongClickCommand { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand DeleteSongCommand { get; }
    public ICommand EditSongCommand { get; }

    private Subject<Song> _songSelected;
    public IObservable<Song> SongSelected => _songSelected;

    private ISongDataService _songDataService;
    private readonly IImageStorageService _imageStorageService;
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;

    public SongSelectViewModel(ISongDataService songDataService, IImageStorageService imageStorageService,
        INotificationService notificationService, ILoggingService loggingService)
    {
        _songDataService = songDataService;
        _imageStorageService = imageStorageService;
        _notificationService = notificationService;
        _loggingService = loggingService;
        _songs = new ObservableCollection<Song>();
        _songSelected = new Subject<Song>();
        _modal = new ModalViewModel();

        // Setup commands
        OpenAddSongModalCommand = ReactiveCommand.Create(() =>
        {
            Modal.Content = CreateAddSongViewModel();
            Modal.IsVisible = true;
        });

        EditSongCommand = ReactiveCommand.Create<Song>((song) =>
        {
            Modal.Content = CreateEditSongViewModel(song);
            Modal.IsVisible = true;
        });

        SongClickCommand = ReactiveCommand.Create((Song song) => _songSelected.OnNext(song));

        ToggleFavoriteCommand = ReactiveCommand.CreateFromTask<Song>(async (song) =>
        {
            song.IsFavorite = !song.IsFavorite;
            await SaveSongsAsync();
        });

        DeleteSongCommand = ReactiveCommand.CreateFromTask<Song>(async (song) =>
        {
            Songs.Remove(song);
            await SaveSongsAsync();
        });

        _ = LoadSongsAsync();
    }

    private async Task LoadSongsAsync()
    {
        try
        {
            Songs = new ObservableCollection<Song>(await _songDataService.LoadSongsAsync());
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error loading songs: {ex.Message}");
        }
    }

    private async Task SaveSongsAsync()
    {
        try
        {
            _notificationService.Show("Saving songs!");
            await _songDataService.SaveSongsAsync(Songs);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error saving songs: {ex.Message}");
        }
    }

    private AddSongModalViewModel CreateAddSongViewModel()
    {
        var addSongVM = new AddSongModalViewModel(_loggingService);
        addSongVM.CancelCommand = ReactiveCommand.Create(() => Modal.IsVisible = false);
        addSongVM.ConfirmCommand = ReactiveCommand.Create(async () =>
        {
            var newSong = new Song
            {
                Title = addSongVM.Title,
                Artist = addSongVM.Artist,
                Notes = addSongVM.Notes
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

    private EditSongModalViewModel CreateEditSongViewModel(Song song)
    {
        var editSongVM = new EditSongModalViewModel(song);
        editSongVM.CancelCommand = ReactiveCommand.Create(() => Modal.IsVisible = false);
        editSongVM.ConfirmCommand = ReactiveCommand.Create(async () =>
        {
            editSongVM.ApplyChanges();
            await SaveSongsAsync();
            Modal.IsVisible = false;
        });

        return editSongVM;
    }
}