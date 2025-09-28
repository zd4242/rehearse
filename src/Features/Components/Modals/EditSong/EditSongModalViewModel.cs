using System.Collections.ObjectModel;
using System.Reactive;
using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Core;
using SongLibrary.Models;

namespace SongLibrary.Features.Components.Modals.EditSong;

public class EditSongModalViewModel : ViewModelBase
{
    [Reactive] public string Title { get; set; }
    [Reactive] public string Artist { get; set; }
    [Reactive] public string Notes { get; set; }
    [Reactive] public string YoutubeUrl { get; set; }
    [Reactive] public bool ShowNotes { get; set; }

    [Reactive] public ObservableCollection<string> CurrentTags { get; set; } = [];
    [Reactive] public string NewTagText { get; set; } = string.Empty;
    public IEnumerable<string> AllKnownTagsForSuggestions { get; } = [];

    private readonly Song _song;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
    public ICommand AddTagCommand { get; }
    public ReactiveCommand<string, Unit> RemoveTagCommand { get; }

    public EditSongModalViewModel(Song song, IEnumerable<string> allKnownTags, bool showNotes = true)
    {
        _song = song;

        ShowNotes = showNotes;
        Title = song.Title;
        Artist = song.Artist ?? string.Empty;
        Notes = song.Notes;
        YoutubeUrl = song.YouTubeUrl ?? string.Empty;

        CurrentTags = new ObservableCollection<string>(song.Tags ?? []);
        AllKnownTagsForSuggestions = allKnownTags ?? [];

        var canAddTag = this.WhenAnyValue(
            x => x.NewTagText,
            (newTag) => !string.IsNullOrWhiteSpace(newTag) &&
                        !CurrentTags.Contains(newTag.Trim(), StringComparer.OrdinalIgnoreCase)
        );

        AddTagCommand = ReactiveCommand.Create(AddTagFromInput, canAddTag);
        RemoveTagCommand = ReactiveCommand.Create<string>(RemoveTag);
    }

    private void AddTagFromInput()
    {
        var tag = NewTagText.Trim();
        if (!string.IsNullOrWhiteSpace(tag) && !CurrentTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            CurrentTags.Add(tag);
        }
        NewTagText = string.Empty;
    }

    private void RemoveTag(string tag)
    {
        if (tag != null)
        {
            CurrentTags.Remove(tag);
        }
    }

    public void ApplyChanges()
    {
        _song.Title = Title;
        _song.Artist = Artist;
        _song.YouTubeUrl = YoutubeUrl;
        _song.Tags = [.. CurrentTags]; // Save tags

        if (ShowNotes)
        {
            _song.Notes = Notes;
        }
    }
}
