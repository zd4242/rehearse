using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Features.Shared.Modals.EditSong;
using Rehearse.Features.SongSelect.Components;
using Rehearse.Features.SongSelect.Components.AddSongModal;
using Rehearse.Models;
using Rehearse.Services.Contracts;
using Avalonia.Input;
using Rehearse.Features.SongSelect.Components.BulkTagEditModal;

namespace Rehearse.Features.SongSelect;

public class SongSelectViewModel : ViewModelBase
{
    [Reactive] private ObservableCollection<Song> Songs { get; set; } = [];
    [Reactive] public ObservableCollection<Song> FilteredSongs { get; set; } = [];
    [Reactive] public ObservableCollection<TagFilterItemViewModel> TagFilterOptions { get; set; } = [];
    [Reactive] public SongViewType ViewType { get; set; }
    [Reactive] public bool ShowFavoritedSongsFirst { get; internal set; }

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

    private SongSortOption _selectedSortOption;
    public SongSortOption SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSortOption, value);
            ApplySort();
        }
    }

    private bool _sortDescending;
    public bool SortDescending
    {
        get => _sortDescending;
        set
        {
            this.RaiseAndSetIfChanged(ref _sortDescending, value);
            ApplySort();
        }
    }

    public IReadOnlyList<SongSortOption> SortOptions { get; } =
    [
        SongSortOption.LastPracticed,
        SongSortOption.Title,
        SongSortOption.Artist
    ];

    // Commands
    public ICommand OpenAddSongModalCommand { get; }
    public ICommand SongClickCommand { get; }
    public ICommand ToggleFavoriteCommand { get; }
    public ICommand DeleteSongCommand { get; }
    public ICommand EditSongCommand { get; }
    public ICommand ToggleSortOrderCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand ToggleViewCommand { get; }
    public ICommand OpenBulkTagEditModalCommand { get; }

    private readonly Subject<Song> _songSelected;
    public IObservable<Song> SongSelected => _songSelected;

    private readonly ISongDataService _songDataService;
    private readonly INotificationService _notificationService;
    private readonly IModalService _modalService;
    private readonly ITagManagementService _tagManagementService;
    private readonly BulkTagEditModalFactory _bulkTagEditModalFactory;
    private readonly SerialDisposable _tagFilterSubscriptions = new();

    public SongSelectViewModel(
         ISongDataService songDataService,
         INotificationService notificationService,
         IModalService modalService,
         IHotkeyService hotkeyService,
         ISettingsService settingsService,
         ITagManagementService tagManagementService,
         BulkTagEditModalFactory bulkTagEditModalFactory)
    {
        _songDataService = songDataService;
        _notificationService = notificationService;
        _modalService = modalService;
        _tagManagementService = tagManagementService;
        _bulkTagEditModalFactory = bulkTagEditModalFactory;
        _songSelected = new Subject<Song>().DisposeWith(Disposables);
        _tagFilterSubscriptions.DisposeWith(Disposables);

        var settings = settingsService.Current;
        ViewType = settings.DefaultViewType;
        ShowFavoritedSongsFirst = settings.ShowFavoritedSongsFirst;
        _selectedSortOption = settings.DefaultSortOption;
        _sortDescending = settings.DefaultSortDescending;

        // Instantiate Commands
        SongClickCommand = ReactiveCommand.Create((Song song) => _songSelected.OnNext(song)).DisposeWith(Disposables);
        ToggleSortOrderCommand = ReactiveCommand.Create(() => { SortDescending = !SortDescending; }).DisposeWith(Disposables);
        ClearSearchCommand = ReactiveCommand.Create(() => SearchText = string.Empty).DisposeWith(Disposables);
        ToggleFavoriteCommand = ReactiveCommand.CreateFromTask<Song>(ToggleSongFavoriteStatus).DisposeWith(Disposables);
        DeleteSongCommand = ReactiveCommand.CreateFromTask<Song>(DeleteSong).DisposeWith(Disposables);

        OpenAddSongModalCommand = ReactiveCommand.Create(() =>
        {
            _modalService.ShowModal(CreateAddSongViewModel());
        }).DisposeWith(Disposables);

        EditSongCommand = ReactiveCommand.Create<Song>((song) =>
            _modalService.ShowModal(CreateEditSongViewModel(song))
        ).DisposeWith(Disposables);

        ToggleViewCommand = ReactiveCommand.Create(() =>
        {
            ViewType = ViewType == SongViewType.Grid ? SongViewType.Details : SongViewType.Grid;
        }).DisposeWith(Disposables);

        OpenBulkTagEditModalCommand = ReactiveCommand.Create(OpenBulkTagEditModal).DisposeWith(Disposables);

        _tagManagementService.AllKnownTagsObservable
            .ObserveOn(RxApp.MainThreadScheduler) // Ensure UI updates are on the main thread
            .Subscribe(knownTags => UpdateTagFilterOptions(knownTags, preserveSelection: true))
            .DisposeWith(Disposables);

        // Load songs
        _ = LoadSongsAsync();

        _songDataService.SongsUpdated
            .Skip(1)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(SyncSongsFromService)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.ShowFavoritedSongsFirst)
            .Subscribe(_ => ApplySearchFilters())
            .DisposeWith(Disposables);

        SetUpHotkeys(hotkeyService);
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // ctrl + 'F' -> Request "FocusSearch"
            hotkeyService.RegisterKey(
                new KeyGesture(Key.F, KeyModifiers.Control),
                ReactiveCommand.Create(() => RequestViewAction(SongSelectViewActions.FocusSearch))
            ).DisposeWith(d);

            // esc -> Request "ClearSearch"
            hotkeyService.RegisterKey(
                new KeyGesture(Key.Escape),
                ReactiveCommand.Create(() => RequestViewAction(SongSelectViewActions.ClearAndUnfocusSearch))
            ).DisposeWith(d);

            // ctrl + 'N' -> open add song modal
            hotkeyService.RegisterKey(
                new KeyGesture(Key.N, KeyModifiers.Control),
                OpenAddSongModalCommand
            ).DisposeWith(d);
        });
    }

    private async Task LoadSongsAsync()
    {
        try
        {
            var result = await _songDataService.LoadSongsAsync();
            Songs = new ObservableCollection<Song>(result.Songs);
            ApplySearchFilters();

            if (result.RestoredFromBackup)
                _notificationService.ShowWarning($"Your song data could not be read, so {result.Songs.Count} songs were restored from the latest backup.");
            else if (result.MigratedFrom is { } oldVersion)
                _notificationService.ShowInformation($"Upgraded {result.Songs.Count} songs from the {oldVersion} data format.");
            else
                _notificationService.ShowInformation($"Loaded {result.Songs.Count} songs.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Error loading songs: {ex.Message}", ex);
        }
    }

    private void SyncSongsFromService(IReadOnlyList<Song> latestSongs)
    {
        var currentIds = Songs.Select(s => s.Id).ToHashSet();
        var latestIds = latestSongs.Select(s => s.Id).ToHashSet();
        if (currentIds.SetEquals(latestIds))
            return;

        Songs = new ObservableCollection<Song>(latestSongs);
        ApplySearchFilters();
    }

    private void UpdateTagFilterOptions(IReadOnlyList<string> knownTags, bool preserveSelection = false)
    {
        var previouslySelectedTags = preserveSelection
            ? TagFilterOptions.Where(tfo => tfo.IsSelected).Select(tfo => tfo.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // The options are rebuilt wholesale, so the previous set's subscriptions are replaced with them.
        var subscriptions = new CompositeDisposable();
        _tagFilterSubscriptions.Disposable = subscriptions;

        TagFilterOptions.Clear();
        foreach (var tagName in knownTags)
        {
            var tagFilter = new TagFilterItemViewModel(tagName)
            {
                IsSelected = previouslySelectedTags.Contains(tagName)
            };

            // Subscribe to IsSelected changes to re-filter
            tagFilter.WhenAnyValue(x => x.IsSelected)
                 .Skip(1)
                 .ObserveOn(RxApp.MainThreadScheduler)
                 .Subscribe(_ => ApplySearchFilters())
                 .DisposeWith(subscriptions);

            TagFilterOptions.Add(tagFilter);
        }
    }

    private void ApplySearchFilters()
    {
        var songs = Songs.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var search = SearchText.Trim().ToLower();
            songs = songs.Where(song =>
                song.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                (song.Artist?.ToLower()?.Contains(search) ?? false));
        }

        var selectedFilterTags = TagFilterOptions
            .Where(tfo => tfo.IsSelected)
            .Select(tfo => tfo.Name);

        if (selectedFilterTags.Any())
        {
            songs = songs.Where(song =>
                selectedFilterTags.All(filterTag =>
                    song.Tags != null && song.Tags.Contains(filterTag, StringComparer.OrdinalIgnoreCase)
                )
            );
        }

        var filteredList = songs.ToList();
        ApplySortToList(filteredList);
        FilteredSongs = new ObservableCollection<Song>(filteredList);
    }

    public void ApplySort()
    {
        var currentList = FilteredSongs.ToList();
        ApplySortToList(currentList);
        FilteredSongs = new ObservableCollection<Song>(currentList);
    }

    private void ApplySortToList(List<Song> list)
    {
        IOrderedEnumerable<Song> sortedQuery;

        if (ShowFavoritedSongsFirst)
        {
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
        }
        else
        {
            sortedQuery = SelectedSortOption switch
            {
                SongSortOption.Title => SortDescending
                    ? list.OrderByDescending(s => s.Title)
                    : list.OrderBy(s => s.Title),

                SongSortOption.Artist => SortDescending
                    ? list.OrderByDescending(s => s.Artist ?? string.Empty)
                    : list.OrderBy(s => s.Artist ?? string.Empty),

                SongSortOption.LastPracticed or _ => SortDescending
                    ? list.OrderByDescending(s => s.LastPracticed)
                    : list.OrderBy(s => s.LastPracticed)
            };
        }

        var sortedList = sortedQuery.ToList();
        list.Clear();
        list.AddRange(sortedList);
    }

    private void OpenBulkTagEditModal()
    {
        RequestViewAction(SongSelectViewActions.CloseFilterMenuFlyout);

        var modalVm = _bulkTagEditModalFactory(Songs);

        _modalService.ShowModal(modalVm);
    }

    private AddSongModalViewModel CreateAddSongViewModel()
    {
        var addSongVm = new AddSongModalViewModel(_tagManagementService.GetCurrentTags())
        {
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
        };

        addSongVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                var newSong = new Song
                {
                    Title = addSongVm.Title,
                    Artist = addSongVm.Artist,
                    Notes = addSongVm.Notes,
                    Tags = [.. addSongVm.CurrentTags]
                };

                await _songDataService.SaveSongAsync(newSong);
                _notificationService.ShowSuccess("Song added.");

                if (!Songs.Contains(newSong))
                {
                    Songs.Add(newSong);
                    ApplySearchFilters();
                }

                _modalService.CloseModal();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to add song: {ex.Message}", ex);
            }
        });

        return addSongVm;
    }

    private EditSongModalViewModel CreateEditSongViewModel(Song song)
    {
        var editSongVm = new EditSongModalViewModel(song, _tagManagementService.GetCurrentTags())
        {
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
        };

        editSongVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            try
            {
                editSongVm.ApplyChanges();
                await _songDataService.SaveSongAsync(song);
                _notificationService.ShowSuccess("Song saved.");
                _modalService.CloseModal();
            }
            catch (Exception ex)
            {
                _notificationService.ShowError($"Failed to save changes: {ex.Message}", ex);
            }
        });

        return editSongVm;
    }

    private async Task ToggleSongFavoriteStatus(Song song)
    {
        try
        {
            song.IsFavorite = !song.IsFavorite;
            await _songDataService.SaveSongAsync(song);
            ApplySearchFilters();
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to update favorite status: {ex.Message}", ex);
            song.IsFavorite = !song.IsFavorite; // Revert the toggle if save failed
        }
    }

    private async Task DeleteSong(Song song)
    {
        try
        {
            await _songDataService.DeleteSongAsync(song);
            Songs.Remove(song);
            ApplySearchFilters();
        }
        catch (Exception ex)
        {
            _notificationService.ShowError($"Failed to delete song: {ex.Message}", ex);
        }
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