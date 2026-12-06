using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public abstract class VideoMediaBase : MediaBase
{
    [Reactive] public ObservableCollection<ILoopItem> Items { get; set; } = [];
    [Reactive] public Guid? LinkedMediaId { get; set; }
    [Reactive] public bool IsLinkPrimary { get; set; }
    [Reactive] public bool IsLocked { get; set; }
    [Reactive] public bool IsRippleModeEnabled { get; set; }

    [JsonIgnore]
    public IEnumerable<LoopSection> AllLoopSections =>
        Items.SelectMany(i => i is LoopSectionGroup g
            ? (IEnumerable<LoopSection>)g.Sections
            : [(LoopSection)i]);
}
