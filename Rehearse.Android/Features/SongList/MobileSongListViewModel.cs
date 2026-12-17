using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Enums;
using Rehearse.Mobile.Services;
using Rehearse.Models;
using Rehearse.Models.Media;

namespace Rehearse.Mobile.Features.SongList;

public sealed class MobileTagChipViewModel : ReactiveObject
{
    public string Name { get; }
    [Reactive] public bool IsSelected { get; set; }

    public MobileTagChipViewModel(string name)
    {
        Name = name;
    }
}

public sealed class MobileSongCardViewModel : ReactiveObject
{
    public Song Song { get; }
    public string Title => Song.Title;
    public string Artist => Song.Artist ?? string.Empty;
    public bool HasArtist => !string.IsNullOrWhiteSpace(Song.Artist);
    public bool IsFavorite => Song.IsFavorite;
    public IReadOnlyList<string> Tags => Song.Tags;
    public bool HasTags => Song.Tags.Count > 0;
    public int TablaturePageCount { get; }
    public bool HasTabs => TablaturePageCount > 0;
    public string TabBadgeText => TablaturePageCount == 1 ? "1 tab page" : $"{TablaturePageCount} tab pages";
    public bool HasYouTube { get; }
    public bool HasLocalVideo { get; }

    public MobileSongCardViewModel(Song song)
    {
        Song = song;
        TablaturePageCount = song.Media.OfType<TablatureMedia>().Sum(t => t.ImageIds.Count);
        HasYouTube = song.Media.OfType<YouTubeVideoMedia>().Any(v => !string.IsNullOrWhiteSpace(v.YouTubeUrl))
            || song.Media.OfType<LocalVideoMedia>().Any(v => !string.IsNullOrWhiteSpace(v.SourceYouTubeUrl));
        HasLocalVideo = song.Media.OfType<LocalVideoMedia>().Any();
    }
}

public sealed class MobileSongListViewModel : ViewModelBase
{
    private readonly MobileLibraryRepository _repository;
    private readonly MobileStateStore _stateStore;
    private readonly Subject<Song> _songSelected = new();
    private readonly Subject<Unit> _openSyncRequested = new();
    private readonly Subject<Unit> _quickSyncRequested = new();

    private IReadOnlyList<Song> _allSongs = [];

    public ObservableCollection<MobileSongCardViewModel> FilteredSongs { get; } = [];
    public ObservableCollection<MobileTagChipViewModel> TagChips { get; } = [];

    [Reactive] public string SearchText { get; set; } = string.Empty;
    [Reactive] public bool TabsOnlyFilter { get; set; }
    [Reactive] public bool ShowFavoritesFirst { get; set; } = true;
    [Reactive] public SongSortOption SortOption { get; set; } = SongSortOption.LastPracticed;
    [Reactive] public bool SortDescending { get; set; } = true;

    [Reactive] public bool HasAnySongs { get; private set; }
    [Reactive] public bool HasFilteredSongs { get; private set; }
    [Reactive] public bool HasTags { get; private set; }
    [Reactive] public string SummaryText { get; private set; } = string.Empty;

    [Reactive] public bool IsQuickSyncing { get; set; }
    [Reactive] public string QuickSyncStatus { get; set; } = string.Empty;
    [Reactive] public double QuickSyncProgress { get; set; }
    [Reactive] public string? SyncToastMessage { get; set; }

    [ObservableAsProperty] public string SortButtonText { get; } = "Recent";
    [ObservableAsProperty] public bool HasSearchText { get; }

    public IObservable<Song> SongSelected => _songSelected.AsObservable();
    public IObservable<Unit> OpenSyncRequested => _openSyncRequested.AsObservable();
    public IObservable<Unit> QuickSyncRequested => _quickSyncRequested.AsObservable();

    public ICommand SelectSongCommand { get; }
    public ICommand ToggleTagCommand { get; }
    public ICommand ToggleTabsOnlyCommand { get; }
    public ICommand ToggleFavoritesFirstCommand { get; }
    public ICommand CycleSortCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand QuickSyncCommand { get; }
    public ICommand OpenSyncSettingsCommand { get; }

    public MobileSongListViewModel(
        MobileLibraryRepository repository,
        MobileStateStore stateStore)
    {
        _repository = repository;
        _stateStore = stateStore;

        TabsOnlyFilter = stateStore.Current.TabsOnlyFilter;
        ShowFavoritesFirst = stateStore.Current.ShowFavoritesFirst;
        SortOption = stateStore.Current.SortOption;
        SortDescending = stateStore.Current.SortDescending;

        SelectSongCommand = ReactiveCommand.Create<MobileSongCardViewModel>(card =>
        {
            _songSelected.OnNext(card.Song);
        });

        ToggleTagCommand = ReactiveCommand.Create<MobileTagChipViewModel>(chip =>
        {
            chip.IsSelected = !chip.IsSelected;
            ApplyFiltersAndSort();
        });

        ToggleTabsOnlyCommand = ReactiveCommand.Create(() =>
        {
            TabsOnlyFilter = !TabsOnlyFilter;
            _stateStore.Update(s => s.TabsOnlyFilter = TabsOnlyFilter);
            ApplyFiltersAndSort();
        });

        ToggleFavoritesFirstCommand = ReactiveCommand.Create(() =>
        {
            ShowFavoritesFirst = !ShowFavoritesFirst;
            _stateStore.Update(s => s.ShowFavoritesFirst = ShowFavoritesFirst);
            ApplyFiltersAndSort();
        });

        CycleSortCommand = ReactiveCommand.Create(() =>
        {
            (SortOption, SortDescending) = SortOption switch
            {
                SongSortOption.LastPracticed => (SongSortOption.Title, false),
                SongSortOption.Title => (SongSortOption.Artist, false),
                _ => (SongSortOption.LastPracticed, true)
            };

            _stateStore.Update(s =>
            {
                s.SortOption = SortOption;
                s.SortDescending = SortDescending;
            });

            ApplyFiltersAndSort();
        });

        ClearSearchCommand = ReactiveCommand.Create(() =>
        {
            SearchText = string.Empty;
        });

        QuickSyncCommand = ReactiveCommand.Create(() =>
        {
            if (_stateStore.IsPaired)
                _quickSyncRequested.OnNext(Unit.Default);
            else
                _openSyncRequested.OnNext(Unit.Default);
        });

        OpenSyncSettingsCommand = ReactiveCommand.Create(() =>
        {
            _openSyncRequested.OnNext(Unit.Default);
        });

        this.WhenAnyValue(x => x.SortOption)
            .Select(opt => opt switch
            {
                SongSortOption.LastPracticed => "Sort: Recent",
                SongSortOption.Title => "Sort: Title",
                SongSortOption.Artist => "Sort: Artist",
                _ => "Sort"
            })
            .ToPropertyEx(this, x => x.SortButtonText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SearchText)
            .Select(t => !string.IsNullOrWhiteSpace(t))
            .ToPropertyEx(this, x => x.HasSearchText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SearchText)
            .Skip(1)
            .Throttle(TimeSpan.FromMilliseconds(120))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(_ => ApplyFiltersAndSort())
            .DisposeWith(Disposables);

        _repository.SongsUpdated
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(OnSongsUpdated)
            .DisposeWith(Disposables);
    }

    private void OnSongsUpdated(IReadOnlyList<Song> songs)
    {
        _allSongs = songs;
        HasAnySongs = songs.Count > 0;
        RebuildTagChips(songs);
        ApplyFiltersAndSort();
    }

    private void RebuildTagChips(IReadOnlyList<Song> songs)
    {
        var previouslySelected = TagChips
            .Where(c => c.IsSelected)
            .Select(c => c.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        TagChips.Clear();
        var distinctTags = songs
            .SelectMany(s => s.Tags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase);

        foreach (var tag in distinctTags)
        {
            var chip = new MobileTagChipViewModel(tag)
            {
                IsSelected = previouslySelected.Contains(tag)
            };
            TagChips.Add(chip);
        }

        HasTags = TagChips.Count > 0;
    }

    private void ApplyFiltersAndSort()
    {
        var query = SearchText.Trim();
        var activeTags = TagChips
            .Where(c => c.IsSelected)
            .Select(c => c.Name)
            .ToList();

        IEnumerable<Song> matches = _allSongs;

        if (!string.IsNullOrEmpty(query))
        {
            matches = matches.Where(s =>
                s.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(s.Artist) && s.Artist.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        if (TabsOnlyFilter)
            matches = matches.Where(s => s.Media.OfType<TablatureMedia>().Any(t => t.ImageIds.Count > 0));

        if (activeTags.Count > 0)
        {
            matches = matches.Where(s =>
                activeTags.All(tag => s.Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))));
        }

        IOrderedEnumerable<Song> ordered = ShowFavoritesFirst
            ? matches.OrderByDescending(s => s.IsFavorite)
            : matches.OrderBy(_ => 0);

        ordered = (SortOption, SortDescending) switch
        {
            (SongSortOption.LastPracticed, true) => ordered.ThenByDescending(s => s.LastPracticed),
            (SongSortOption.LastPracticed, false) => ordered.ThenBy(s => s.LastPracticed),
            (SongSortOption.Title, true) => ordered.ThenByDescending(s => s.Title, StringComparer.OrdinalIgnoreCase),
            (SongSortOption.Title, false) => ordered.ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase),
            (SongSortOption.Artist, true) => ordered.ThenByDescending(s => s.Artist ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase),
            (SongSortOption.Artist, false) => ordered.ThenBy(s => s.Artist ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase),
            _ => ordered.ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
        };

        FilteredSongs.Clear();
        foreach (var song in ordered)
            FilteredSongs.Add(new MobileSongCardViewModel(song));

        HasFilteredSongs = FilteredSongs.Count > 0;
        SummaryText = _allSongs.Count == FilteredSongs.Count
            ? $"{_allSongs.Count} songs"
            : $"{FilteredSongs.Count} of {_allSongs.Count} songs";
    }
}
