using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace SongLibrary.Models;

public class LoopSection : ReactiveObject
{
    [Reactive] public string? Name { get; set; }
    [Reactive] public TimeSpan? StartTime { get; set; }
    [Reactive] public TimeSpan? EndTime { get; set; }
}
