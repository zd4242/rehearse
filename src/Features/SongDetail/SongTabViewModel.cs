using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail;

public class SongTabViewModel : ReactiveObject
{
    [Reactive] public required SongMedia Media { get; set; } 
    [Reactive] public ViewModelBase? ViewModel { get; set; } // VideoPlayerVM or TablatureDisplayVM
    [Reactive] public string Title { get; set; } = string.Empty;
    [Reactive] public bool IsHomeTab { get; set; }

    public ICommand? CloseCommand { get; set; }
}