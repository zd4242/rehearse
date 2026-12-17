using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class YouTubeVideoMedia : VideoMediaBase
{
    [Reactive] public string? YouTubeUrl { get; set; }

    public YouTubeVideoMedia()
    {
        Title = "YT Video";
    }
}