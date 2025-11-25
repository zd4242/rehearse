using System.Collections.ObjectModel;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class LocalVideoMedia : SongMediaBase
{
    public Guid VideoId { get; set; }

    [Reactive] public string? VideoTitle { get; set; }
    [Reactive] public ObservableCollection<LoopSection> LoopSections { get; set; } = [];

    // metadata
    // public Guid? YoutubeMediaSource { get; set; }
    // public string? VideoQualityLabel { get; set; }

    public LocalVideoMedia()
    {
        Title = "Video";
    }
}