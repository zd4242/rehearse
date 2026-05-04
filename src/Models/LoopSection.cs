using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models;

public class LoopSection : ReactiveObject
{
    [Reactive] public string? Name { get; set; }
    [Reactive] public TimeSpan? StartTime { get; set; }
    [Reactive] public TimeSpan? EndTime { get; set; }
    [Reactive] public bool IsPreviewHighlighted { get; set; }
}
