using System.Text.Json.Serialization;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

public class LocalVideoMedia : VideoMediaBase
{
    public Guid VideoId { get; set; }

    [Reactive] public string? VideoTitle { get; set; }

    [Reactive] public string? SourceYouTubeUrl { get; set; }

    [Reactive]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseYouTubePlayer { get; set; }

    [JsonIgnore]
    public bool HasYouTubeSource => !string.IsNullOrWhiteSpace(SourceYouTubeUrl);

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