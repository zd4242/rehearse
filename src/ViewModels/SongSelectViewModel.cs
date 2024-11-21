using DynamicData;
using ReactiveUI;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reactive.Subjects;
using System.Windows.Input;
using SongLibrary.Enums;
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

    private ObservableCollection<Song> _filteredSongs;
    public ObservableCollection<Song> FilteredSongs
    {
        get => _filteredSongs;
        private set => this.RaiseAndSetIfChanged(ref _filteredSongs, value);
    }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            this.RaiseAndSetIfChanged(ref _searchText, value);
            ApplySearchFilters();
        }
    }

    private SongSortOption _selectedSortOption = SongSortOption.LastPracticed;
    public SongSortOption SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSortOption, value);
            ApplySort();
        }
    }

    public IReadOnlyList<SongSortOption> SortOptions { get; } =
    [
        SongSortOption.LastPracticed,
        SongSortOption.Title,
        SongSortOption.Artist
    ];

    private bool _sortDescending = true;
    public bool SortDescending
    {
        get => _sortDescending;
        set
        {
            this.RaiseAndSetIfChanged(ref _sortDescending, value);
            ApplySort();
        }
    }

    private SongViewType _viewType = SongViewType.Grid;
    public SongViewType ViewType
    {
        get => _viewType;
        set => this.RaiseAndSetIfChanged(ref _viewType, value);
    }

    private ModalViewModel _modal;
    public ModalViewModel Modal => _modal;

    // Commands
    public ICommand OpenAddSongModalCommand { get; }
    public ICommand SongClickCommand { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand DeleteSongCommand { get; }
    public ICommand EditSongCommand { get; }
    public ICommand ToggleSortOrderCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand ToggleViewCommand { get; }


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
        _filteredSongs = new ObservableCollection<Song>();

        _songSelected = new Subject<Song>();
        _modal = new ModalViewModel();

        // Instantiate Commands
        SongClickCommand = ReactiveCommand.Create((Song song) => _songSelected.OnNext(song));
        ToggleSortOrderCommand = ReactiveCommand.Create(() => { SortDescending = !SortDescending; });
        ClearSearchCommand = ReactiveCommand.Create(() => SearchText = string.Empty);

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

        ToggleFavoriteCommand = ReactiveCommand.CreateFromTask<Song>(async (song) =>
        {
            try
            {
                song.IsFavorite = !song.IsFavorite;
                await _songDataService.SaveSongAsync(song);
                ApplySearchFilters();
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
                ApplySearchFilters();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to delete song: {ex.Message}");
            }
        });

        ToggleViewCommand = ReactiveCommand.Create(() =>
        {
            ViewType = ViewType == SongViewType.Grid ? SongViewType.Details : SongViewType.Grid;
        });

        // Load songs
        _ = LoadSongsAsync();
    }

    private async Task LoadSongsAsync()
    {
        try
        {
            var loadedSongs = await _songDataService.LoadSongsAsync();
            Songs = new ObservableCollection<Song>(loadedSongs);
            ApplySearchFilters();
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error loading songs: {ex.Message}");
            _loggingService.Error("Failed to load songs", ex);
        }
    }

    private void ApplySearchFilters()
    {
        var songs = _songs.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var search = SearchText.Trim().ToLower();
            songs = songs.Where(song =>
                song.Title.ToLower().Contains(search) ||
                (song.Artist?.ToLower()?.Contains(search) ?? false)); // || s.Notes.ToLower().Contains(search)
        }

        var filteredList = songs.ToList();
        ApplySortToList(filteredList);
        FilteredSongs = new ObservableCollection<Song>(filteredList);
    }

    private void ApplySort()
    {
        var currentList = FilteredSongs.ToList();
        ApplySortToList(currentList);
        FilteredSongs = new ObservableCollection<Song>(currentList);
    }

    private void ApplySortToList(IList<Song> list)
    {
        IOrderedEnumerable<Song> sortedQuery;

        var initialQuery = list.OrderByDescending(s => s.IsFavorite);

        sortedQuery = SelectedSortOption switch
        {
            SongSortOption.Title => SortDescending
                ? initialQuery.ThenByDescending(s => s.Title)
                : initialQuery.ThenBy(s => s.Title),

            SongSortOption.Artist => SortDescending
                ? initialQuery.ThenByDescending(s => s.Artist ?? string.Empty)
                : initialQuery.ThenBy(s => s.Artist ?? string.Empty),

            SongSortOption.LastPracticed or _ => SortDescending
                ? initialQuery.ThenByDescending(s => s.LastPracticed)
                : initialQuery.ThenBy(s => s.LastPracticed)
        };

        var sortedList = sortedQuery.ToList();
        list.Clear();
        list.AddRange(sortedList);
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

                await _songDataService.SaveSongAsync(newSong);

                Songs.Add(newSong);
                ApplySearchFilters();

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
                ApplySearchFilters();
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