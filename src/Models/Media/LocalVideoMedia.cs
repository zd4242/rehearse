using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class LocalVideoMedia : VideoMediaBase
{
    public Guid VideoId { get; set; }

    [Reactive] public string? VideoTitle { get; set; }

    public string? SourceYouTubeUrl { get; set; }
    public string? VideoQualityLabel { get; set; }
    public int? VideoWidth { get; set; }
    public int? VideoHeight { get; set; }
    public double? FrameRate { get; set; }
    public string? VideoCodec { get; set; }
    public string? AudioCodec { get; set; }
    public int? AudioBitrateKbps { get; set; }
    public double? DurationSeconds { get; set; }

    public LocalVideoMedia()
    {
        Title = "Local Video";
    }
}