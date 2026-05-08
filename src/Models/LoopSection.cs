using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using System.Text.Json.Serialization;

namespace Rehearse.Models;

public class LoopSection : ReactiveObject
{
    [Reactive] public string? Name { get; set; }
    [Reactive] public TimeSpan? StartTime { get; set; }
    [Reactive] public TimeSpan? EndTime { get; set; }
    [Reactive] public bool IsPreviewHighlighted { get; set; }

    public Color SectionColor { get; set; }

    [Reactive]
    [JsonIgnore]
    public IBrush? ColorBrush { get; set; }

    [Reactive]
    [JsonIgnore]
    public bool IsRenaming { get; set; }

    [Reactive]
    [JsonIgnore]
    public string? EditingName { get; set; }
}
