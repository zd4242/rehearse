using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;

namespace Rehearse.Models;

public class LoopSectionGroup : ReactiveObject, ILoopItem, IInlineRenamable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Reactive] public string? Name { get; set; }
    [Reactive] public bool IsCollapsed { get; set; }
    [Reactive] public ObservableCollection<LoopSection> Sections { get; set; } = [];

    public Color BaseColor { get; set; }

    [Reactive]
    [JsonIgnore]
    public IBrush? ColorBrush { get; set; }

    [Reactive]
    [JsonIgnore]
    public bool IsRenaming { get; set; }

    [Reactive]
    [JsonIgnore]
    public string? EditingName { get; set; }

    [Reactive]
    [JsonIgnore]
    public bool IsDropBefore { get; set; }

    [Reactive]
    [JsonIgnore]
    public bool IsDropAfter { get; set; }

    [Reactive]
    [JsonIgnore]
    public bool IsDropInto { get; set; }

    // null = partial, true = all sections selected, false = none.
    [Reactive]
    [JsonIgnore]
    public bool? SelectionState { get; set; } = false;
}
