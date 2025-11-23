using System.Collections.ObjectModel;
using System.Reactive.Linq;
using System.Windows.Input;
using DynamicData;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongSelect.Components.BulkTagEditModal;

public class BulkTagEditModalViewModel : ViewModelBase
{
    private readonly ISongDataService _songDataService;
    private readonly IModalService _modalService;
    private readonly INotificationService _notificationService;
    private readonly IReadOnlyList<Song> _allSongs;
    private readonly Dictionary<Guid, HashSet<string>> _initialTagStates;

    public ObservableCollection<string> AllTags { get; }
    public ObservableCollection<SongCheckItemViewModel> SongViewModels { get; } = [];
    [Reactive] public IReadOnlyList<SongCheckItemViewModel> FilteredSongs { get; private set; }

    [Reactive] public string SelectedTag { get; set; } = string.Empty;
    [Reactive] public string SongSearchText { get; set; } = "";

    public ICommand ApplyChangesCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SelectAllCommand { get; }
    public ICommand ClearAllCommand { get; }

    public BulkTagEditModalViewModel(
        IReadOnlyList<Song> allSongs,
        ITagManagementService tagManagementService, // <-- Changed from IReadOnlyList<string>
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
        SongViewModels.AddRange(_allSongs.Select(s => new SongCheckItemViewModel(s)));
        FilteredSongs = SongViewModels;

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
        foreach (var songVm in SongViewModels)
        {
            var song = _allSongs.First(s => s.Id == songVm.SongId);
            songVm.SetIsChecked(song.Tags.Contains(selectedTag, StringComparer.OrdinalIgnoreCase));

            // Subscribe to changes on the checkbox
            songVm.WhenAnyValue(x => x.IsChecked)
                .Skip(1) // Skip the initial state set above
                .Subscribe(isChecked => OnSongCheckedChange(song, selectedTag, isChecked));
        }
    }

    private void OnSongCheckedChange(Song song, string tag, bool isChecked)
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
            FilteredSongs = SongViewModels;
        }
        else
        {
            FilteredSongs = SongViewModels
                .Where(s => s.Title.Contains(searchText, StringComparison.OrdinalIgnoreCase) ||
                            s.Artist.Contains(searchText, StringComparison.OrdinalIgnoreCase))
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

        if (dirtySongs.Any())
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