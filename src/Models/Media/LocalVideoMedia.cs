using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class LocalVideoMedia : VideoMediaBase
{
    public Guid VideoId { get; set; }

    [Reactive] public string? VideoTitle { get; set; }

    // metadata
    // public Guid? YoutubeMediaSource { get; set; }
    // public string? VideoQualityLabel { get; set; }

    public LocalVideoMedia()
    {
        Title = "Local Video";
    }
}