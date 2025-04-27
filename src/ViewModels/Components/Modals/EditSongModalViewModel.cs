using System.Windows.Input;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Models;

namespace SongLibrary.ViewModels.Components.Modals;

public class EditSongModalViewModel : ViewModelBase
{
    [Reactive] public string Title { get; set; }
    [Reactive] public string Artist { get; set; }
    [Reactive] public string Notes { get; set; }
    [Reactive] public string YoutubeUrl { get; private set; }
    [Reactive] public bool ShowNotes { get; set; }

    private readonly Song _song;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }

    public EditSongModalViewModel(Song song, bool showNotes = true)
    {
        _song = song;

        ShowNotes = showNotes;
        Title = song.Title;
        Artist = song.Artist ?? string.Empty;
        Notes = song.Notes;
        YoutubeUrl = song.YouTubeUrl ?? string.Empty;
    }

    public void ApplyChanges()
    {
        _song.Title = Title;
        _song.Artist = Artist;
        _song.YouTubeUrl = YoutubeUrl;

        if (ShowNotes)
        {
            _song.Notes = Notes;
        }
    }
}
