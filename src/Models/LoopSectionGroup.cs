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
    [Reactive] public bool IsAutoNamed { get; set; }
    [Reactive] public bool IsCollapsed { get; set; }
    [Reactive] public ObservableCollection<LoopSection> Sections { get; set; } = [];

    // Derived from the group's position by LoopingManager, so it is never persisted.
    [JsonIgnore]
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

    /// <summary>
    /// Copies the persisted state, including independent copies of every section, under a new id.
    /// </summary>
    public LoopSectionGroup Clone() => new()
    {
        Name = Name,
        IsAutoNamed = IsAutoNamed,
        IsCollapsed = IsCollapsed,
        Sections = new ObservableCollection<LoopSection>(Sections.Select(s => s.Clone()))
    };

    ILoopItem ILoopItem.Clone() => Clone();
}
