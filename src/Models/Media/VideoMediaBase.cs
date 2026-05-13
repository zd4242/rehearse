using System.Collections.ObjectModel;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public abstract class VideoMediaBase : MediaBase
{
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];
    [Reactive] public Guid? LinkedMediaId { get; set; }
    [Reactive] public bool IsLinkPrimary { get; set; }
    [Reactive] public bool IsLocked { get; set; }
}