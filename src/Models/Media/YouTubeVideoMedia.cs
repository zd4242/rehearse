using System.Collections.ObjectModel;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class YouTubeVideoMedia : SongMedia
{
    [Reactive] public string? YouTubeUrl { get; set; }
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];

    public YouTubeVideoMedia()
    {
        Title = "YT Video";
    }
}