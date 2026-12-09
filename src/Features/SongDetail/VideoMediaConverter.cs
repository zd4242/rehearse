using Rehearse.Models.Media;

namespace Rehearse.Features.SongDetail;

public static class VideoMediaConverter
{
    public static LocalVideoMedia ConvertYouTubeToLocal(
        YouTubeVideoMedia source,
        Guid videoId,
        string sourceYouTubeUrl,
        string? videoTitle = null,
        string? videoQualityLabel = null,
        int? videoWidth = null,
        int? videoHeight = null,
        double? frameRate = null,
        string? videoCodec = null,
        string? audioCodec = null,
        int? audioBitrateKbps = null)
    {
        return new LocalVideoMedia
        {
            Id = source.Id,
            Title = ResolveConvertedTabTitle(source.Title),
            VideoTitle = videoTitle,
            VideoId = videoId,
            SourceYouTubeUrl = sourceYouTubeUrl,
            UseYouTubePlayer = false,
            Items = source.Items,
            IsLocked = source.IsLocked,
            IsRippleModeEnabled = source.IsRippleModeEnabled,
            LinkedMediaId = source.LinkedMediaId,
            IsLinkPrimary = source.IsLinkPrimary,
            VideoQualityLabel = videoQualityLabel,
            VideoWidth = videoWidth,
            VideoHeight = videoHeight,
            FrameRate = frameRate,
            VideoCodec = videoCodec,
            AudioCodec = audioCodec,
            AudioBitrateKbps = audioBitrateKbps
        };
    }

    public static string ResolveConvertedTabTitle(string? currentTitle)
    {
        if (string.IsNullOrWhiteSpace(currentTitle)
            || string.Equals(currentTitle, "YT Video", StringComparison.OrdinalIgnoreCase)
            || string.Equals(currentTitle, "New YouTube Video", StringComparison.OrdinalIgnoreCase))
        {
            return "Video";
        }

        return currentTitle;
    }
}
