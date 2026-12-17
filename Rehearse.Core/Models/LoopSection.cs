using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using System.Text.Json.Serialization;

namespace Rehearse.Models;

public class LoopSection : ReactiveObject, ILoopItem, IInlineRenamable
{
    /// <summary>
    /// The shortest loop the boundary editing gestures will produce.
    /// </summary>
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(0.5);

    public Guid Id { get; set; } = Guid.NewGuid();

    [Reactive] public string? Name { get; set; }
    [Reactive] public bool IsAutoNamed { get; set; }
    [Reactive] public TimeSpan? StartTime { get; set; }
    [Reactive] public TimeSpan? EndTime { get; set; }

    [Reactive]
    [JsonIgnore]
    public bool IsPreviewHighlighted { get; set; }

    // Derived from the section's position by LoopingManager, so it is never persisted.
    [JsonIgnore]
    public Color SectionColor { get; set; }

    [Reactive]
    [JsonIgnore]
    public IBrush? ColorBrush { get; set; }

    [Reactive]
    [JsonIgnore]
    public LoopSectionGroup? Group { get; set; }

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
    public bool IsSelected { get; set; }

    /// <summary>
    /// Copies the persisted state only; view state such as selection and color is left for the
    /// owning LoopingManager to assign.
    /// </summary>
    public LoopSection Clone() => new()
    {
        Name = Name,
        IsAutoNamed = IsAutoNamed,
        StartTime = StartTime,
        EndTime = EndTime
    };

    ILoopItem ILoopItem.Clone() => Clone();
}
