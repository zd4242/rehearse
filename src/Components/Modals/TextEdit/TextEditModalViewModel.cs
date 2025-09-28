using System.Windows.Input;
using ReactiveUI.Fody.Helpers;
using SongLibrary.Core;

namespace SongLibrary.Features.Components.Modals.TextEdit;

public class TextEditModalViewModel : ViewModelBase
{
    [Reactive] public string Label { get; set; }
    [Reactive] public string Value { get; set; }

    public TextEditModalViewModel(string label, string? initValue = null)
    {
        Label = label;
        Value = initValue ?? string.Empty;
    }

    public ICommand? ConfirmCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
}
