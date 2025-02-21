using System.Windows.Input;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Services.Contracts;

namespace SongLibrary.ViewModels;

public class AddSongModalViewModel : ViewModelBase
{
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public string Artist { get; set; } = string.Empty;
    [Reactive] public string Notes { get; set; } = string.Empty;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
}
