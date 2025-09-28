using System.Windows.Input;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Core;

namespace SongLibrary.Features.Components.Modals.Confirmation;

public class ConfirmationModalViewModel : ViewModelBase
{
    [Reactive] public string Prompt { get; set; } = string.Empty;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
}
