using System.Windows.Input;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;

namespace Rehearse.Features.Shared.Modals.Confirmation;

public class ConfirmationModalViewModel : ViewModelBase
{
    [Reactive] public string Prompt { get; set; } = string.Empty;

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
}
