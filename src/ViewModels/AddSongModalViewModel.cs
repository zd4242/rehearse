using System.Windows.Input;
using ReactiveUI;
using SongLibrary.Services.Contracts;

namespace SongLibrary.ViewModels;

public class AddSongModalViewModel : ViewModelBase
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

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }

    public AddSongModalViewModel(ILoggingService loggingService)
    {
    }
}
