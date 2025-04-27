using System.Windows.Input;
using ReactiveUI.Fody.Helpers;

namespace SongLibrary.ViewModels.Components.Modals;

public class ConfirmationModalViewModel : ViewModelBase
{
    [Reactive] public string Prompt { get; set; } = string.Empty;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
}
