using System.Windows.Input;
using ReactiveUI.Fody.Helpers;

namespace SongLibrary.ViewModels.Components.Modals;

public class AddSongModalViewModel : ViewModelBase
{
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public string Artist { get; set; } = string.Empty;
    [Reactive] public string Notes { get; set; } = string.Empty;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
}
