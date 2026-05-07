using System.Collections.ObjectModel;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public abstract class VideoMediaBase : MediaBase
{
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];
    public Guid? LinkedMediaId { get; set; }
    public bool IsLinkPrimary { get; set; }
}