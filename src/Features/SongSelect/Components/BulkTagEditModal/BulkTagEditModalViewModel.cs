using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Input;
using DynamicData;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongSelect.Components.BulkTagEditModal;

public delegate BulkTagEditModalViewModel BulkTagEditModalFactory(IReadOnlyList<Song> songs);

public class BulkTagEditModalViewModel : ViewModelBase
{
    private readonly ISongDataService _songDataService;
    private readonly IModalService _modalService;
    private readonly INotificationService _notificationService;
    private readonly IReadOnlyList<Song> _allSongs;
    private readonly Dictionary<Guid, HashSet<string>> _initialTagStates;

    private bool _isSyncingTags;

    public ObservableCollection<string> AllTags { get; }
    public ObservableCollection<SongCheckBoxItemViewModel> SongCheckBoxItems { get; } = [];
    [Reactive] public IReadOnlyList<SongCheckBoxItemViewModel> FilteredSongs { get; private set; }

    [Reactive] public string SelectedTag { get; set; } = string.Empty;
    [Reactive] public string SongSearchText { get; set; } = "";

    public ICommand ApplyChangesCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand ClearAllCommand { get; }

    public BulkTagEditModalViewModel(
        IReadOnlyList<Song> allSongs,
        ITagManagementService tagManagementService,
        ISongDataService songDataService,
        IModalService modalService,
        INotificationService notificationService)
    {
        _allSongs = allSongs;
        _songDataService = songDataService;
        _modalService = modalService;
        _notificationService = notificationService;

        // Store initial state for cancellation
        _initialTagStates = _allSongs.ToDictionary(s => s.Id, s => new HashSet<string>(s.Tags));

        // Get the tags from the injected service
        AllTags = new ObservableCollection<string>(tagManagementService.GetCurrentTags());

        SongCheckBoxItems.AddRange(_allSongs
            .OrderBy(s => s.Title)
            .ThenBy(s => s.Artist)
            .Select(s => new SongCheckBoxItemViewModel(s)));

        FilteredSongs = SongCheckBoxItems;

        foreach (var songVm in SongCheckBoxItems)
        {
            songVm.WhenAnyValue(x => x.IsChecked)
                .Where(_ => !_isSyncingTags) // Ignore changes happening while we are loading a tag
                .Subscribe(isChecked =>
                {
                    if (!string.IsNullOrEmpty(SelectedTag))
                    {
                        var song = _allSongs.First(s => s.Id == songVm.SongId);
                        OnSongCheckedChange(song, SelectedTag, isChecked);
                    }
                })
                .DisposeWith(Disposables);
        }

        this.WhenAnyValue(x => x.SelectedTag)
            .WhereNotNull()
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(UpdateSongCheckstatesForTag);

        this.WhenAnyValue(x => x.SongSearchText)
            .Throttle(TimeSpan.FromMilliseconds(200))
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(ApplySongFilter);

        ApplyChangesCommand = ReactiveCommand.CreateFromTask(ApplyChanges);
        CancelCommand = ReactiveCommand.Create(CancelChanges);
        SelectAllCommand = ReactiveCommand.Create(() => SetAllFilteredSongsCheckState(true), this.WhenAnyValue(x => x.SelectedTag, tag => !string.IsNullOrEmpty(tag)));
        ClearAllCommand = ReactiveCommand.Create(() => SetAllFilteredSongsCheckState(false), this.WhenAnyValue(x => x.SelectedTag, tag => !string.IsNullOrEmpty(tag)));
    }

    private void UpdateSongCheckstatesForTag(string selectedTag)
    {
        _isSyncingTags = true; // Set flag to prevent triggering the Save logic
        try
        {
            foreach (var songCheckBoxItem in SongCheckBoxItems)
            {
                var song = _allSongs.First(s => s.Id == songCheckBoxItem.SongId);
                songCheckBoxItem.IsChecked = song.Tags.Contains(selectedTag, StringComparer.OrdinalIgnoreCase);
            }
        }
        finally
        {
            _isSyncingTags = false;
        }
    }

    private static void OnSongCheckedChange(Song song, string tag, bool isChecked)
    {
        var tagExists = song.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);

        if (isChecked && !tagExists)
        {
            song.Tags.Add(tag);
        }
        else if (!isChecked && tagExists)
        {
            var tagToRemove = song.Tags.First(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));
            song.Tags.Remove(tagToRemove);
        }
    }

    private void ApplySongFilter(string searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            FilteredSongs = SongCheckBoxItems;
        }
        else
        {
            // Add OrderBy to ensure filtered results are also alphabetical
            FilteredSongs = SongCheckBoxItems
                .Where(s => s.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                            s.Artist.Contains(searchText, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.Title)
                .ToList();
        }
    }

    private void SetAllFilteredSongsCheckState(bool isChecked)
    {
        foreach (var songVm in FilteredSongs)
        {
            songVm.IsChecked = isChecked;
        }
    }

    private async Task ApplyChanges()
    {
        var dirtySongs = _allSongs.Where(song =>
            !_initialTagStates[song.Id].SetEquals(song.Tags)
        ).ToList();

        if (dirtySongs.Count != 0)
        {
            foreach (var song in dirtySongs)
            {
                // This will save the entire song file on each iteration.
                // An improved ISongDataService could batch this.
                await _songDataService.SaveSongAsync(song, showSuccessNotification: false);
            }
            _notificationService.ShowInformation($"{dirtySongs.Count} songs updated successfully.");
        }

        _modalService.CloseModal();
    }

    private void CancelChanges()
    {
        // Revert changes on the original song objects
        foreach (var song in _allSongs)
        {
            if (!_initialTagStates.TryGetValue(song.Id, out var originalTags))
                continue;

            var currentTags = new HashSet<string>(song.Tags);
            if (originalTags.SetEquals(currentTags))
                continue;

            song.Tags.Clear();
            foreach (var tag in originalTags)
            {
                song.Tags.Add(tag);
            }
        }

        _modalService.CloseModal();
    }
}