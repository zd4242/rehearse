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

    private readonly ISongDataService _songDataService;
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
            try
            {
                song.IsFavorite = !song.IsFavorite;
                await _songDataService.SaveSongAsync(song);
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to update favorite status: {ex.Message}");
                // Revert the toggle if save failed
                song.IsFavorite = !song.IsFavorite;
            }
        });

        DeleteSongCommand = ReactiveCommand.CreateFromTask<Song>(async (song) =>
        {
            try
            {
                await _songDataService.DeleteSongAsync(song);
                Songs.Remove(song);
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to delete song: {ex.Message}");
            }
        });

        _ = LoadSongsAsync();
    }

    private async Task LoadSongsAsync()
    {
        try
        {
            var loadedSongs = await _songDataService.LoadSongsAsync();
            Songs = new ObservableCollection<Song>(loadedSongs);
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error loading songs: {ex.Message}");
            _loggingService.Error("Failed to load songs", ex);
        }
    }

    private AddSongModalViewModel CreateAddSongViewModel()
    {
        var addSongVM = new AddSongModalViewModel(_loggingService);
        addSongVM.CancelCommand = ReactiveCommand.Create(() => Modal.IsVisible = false);
        addSongVM.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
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

                await _songDataService.SaveSongAsync(newSong);
                Songs.Add(newSong);
                Modal.IsVisible = false;
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to add song: {ex.Message}");
                _loggingService.Error("Failed to add new song", ex);
            }
        });

        return addSongVM;
    }

    private EditSongModalViewModel CreateEditSongViewModel(Song song)
    {
        var editSongVM = new EditSongModalViewModel(song);
        editSongVM.CancelCommand = ReactiveCommand.Create(() => Modal.IsVisible = false);
        editSongVM.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                editSongVM.ApplyChanges();
                await _songDataService.SaveSongAsync(song);
                Modal.IsVisible = false;
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to save changes: {ex.Message}");
                _loggingService.Error("Failed to save song changes", ex);
            }
        });

        return editSongVM;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _songSelected.Dispose();
        }
        base.Dispose(disposing);
    }
}