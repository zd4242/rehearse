using System.Windows.Input;
using ReactiveUI;
using SongLibrary.Models;

namespace SongLibrary.ViewModels;

public class EditSongModalViewModel : ViewModelBase
{
    private string _title = string.Empty;
    public string Title
    {
        get => _title;
        set => this.RaiseAndSetIfChanged(ref _title, value);
    }

    private string _artist = string.Empty;
    public string Artist
    {
        get => _artist;
        set => this.RaiseAndSetIfChanged(ref _artist, value);
    }

    private string _notes = string.Empty;
    public string Notes
    {
        get => _notes;
        set => this.RaiseAndSetIfChanged(ref _notes, value);
    }

    private readonly Song _song;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }

    public EditSongModalViewModel(Song song)
    {
        _song = song;

        Title = song.Title;
        Artist = song.Artist ?? string.Empty;
        Notes = song.Notes;
    }

    public void ApplyChanges()
    {
        _song.Title = Title;
        _song.Artist = Artist;
        _song.Notes = Notes;
    }
}
