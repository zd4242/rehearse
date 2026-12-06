using Rehearse.Enums;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Features.Shared.Modals.YouTubeDownload;

public enum VideoCodecFamily
{
    H264,
    Hevc,
    Vp9,
    Av1,
    Other
}

public sealed record VideoStreamOption(
    IVideoStreamInfo Stream,
    VideoCodecFamily CodecFamily,
    string DisplayLabel)
{
    public static VideoCodecFamily ClassifyCodec(string? videoCodec)
    {
        if (string.IsNullOrWhiteSpace(videoCodec))
            return VideoCodecFamily.Other;

        if (videoCodec.StartsWith("avc1", StringComparison.OrdinalIgnoreCase)
            || videoCodec.StartsWith("avc3", StringComparison.OrdinalIgnoreCase))
            return VideoCodecFamily.H264;

        if (videoCodec.StartsWith("av01", StringComparison.OrdinalIgnoreCase))
            return VideoCodecFamily.Av1;

        if (videoCodec.StartsWith("hev1", StringComparison.OrdinalIgnoreCase)
            || videoCodec.StartsWith("hvc1", StringComparison.OrdinalIgnoreCase))
            return VideoCodecFamily.Hevc;

        if (videoCodec.StartsWith("vp9", StringComparison.OrdinalIgnoreCase)
            || videoCodec.StartsWith("vp09", StringComparison.OrdinalIgnoreCase))
            return VideoCodecFamily.Vp9;

        return VideoCodecFamily.Other;
    }

    public static int GetCodecPriority(VideoCodecFamily codecFamily) => codecFamily switch
    {
        VideoCodecFamily.H264 => 0,
        VideoCodecFamily.Hevc => 1,
        VideoCodecFamily.Vp9 => 2,
        VideoCodecFamily.Av1 => 3,
        _ => 4
    };

    /// <summary>
    /// Filters to MP4 streams and removes duplicate streams that share both resolution label and codec family,
    /// keeping the highest-bitrate stream for each pair.
    /// </summary>
    public static IReadOnlyList<IVideoStreamInfo> DeduplicateMp4Streams(IEnumerable<IVideoStreamInfo> streams)
    {
        return streams
            .Where(s => s.Container == Container.Mp4)
            .GroupBy(s => (s.VideoQuality.Label, Codec: ClassifyCodec(s.VideoCodec)))
            .Select(g => g
                .OrderByDescending(s => s.Bitrate)
                .ThenByDescending(s => s.Size)
                .First())
            .OrderByDescending(s => s.VideoQuality)
            .ThenBy(s => GetCodecPriority(ClassifyCodec(s.VideoCodec)))
            .ToList();
    }

    /// <summary>
    /// Returns true if at least one resolution offers both a non-AV1 stream and an AV1 alternative.
    /// </summary>
    public static bool HasAlternativeAv1Options(IEnumerable<IVideoStreamInfo> deduplicatedStreams)
    {
        return deduplicatedStreams
            .GroupBy(s => s.VideoQuality.Label)
            .Any(g =>
                g.Any(s => ClassifyCodec(s.VideoCodec) == VideoCodecFamily.Av1)
                && g.Any(s => ClassifyCodec(s.VideoCodec) != VideoCodecFamily.Av1));
    }

    public static IReadOnlyList<VideoStreamOption> BuildOptions(
        IReadOnlyList<IVideoStreamInfo> deduplicatedStreams,
        bool showAv1Options)
    {
        var selectedStreams = showAv1Options
            ? deduplicatedStreams
            : deduplicatedStreams
                .GroupBy(s => s.VideoQuality.Label)
                .Select(g => g
                    .OrderBy(s => GetCodecPriority(ClassifyCodec(s.VideoCodec)))
                    .First())
                .OrderByDescending(s => s.VideoQuality)
                .ToList();

        return selectedStreams
            .Select(s =>
            {
                var codec = ClassifyCodec(s.VideoCodec);
                var label = FormatLabel(s, codec, showAv1Options);
                return new VideoStreamOption(s, codec, label);
            })
            .ToList();
    }

    public static VideoStreamOption? SelectDefaultOption(
        IReadOnlyList<VideoStreamOption> options,
        DefaultDownloadQuality preferredQuality)
    {
        if (options.Count == 0)
            return null;

        var maxHeight = preferredQuality.GetMaxHeight();
        if (maxHeight == null)
            return options[0];

        return SelectOptionAtOrBelowHeight(options, maxHeight.Value);
    }

    public static VideoStreamOption? SelectOptionAtOrBelowHeight(
        IReadOnlyList<VideoStreamOption> options,
        int maxHeight)
    {
        if (options.Count == 0)
            return null;

        var matching = options.FirstOrDefault(o => o.Stream.VideoQuality.MaxHeight <= maxHeight);
        return matching ?? options[^1];
    }

    private static string FormatLabel(IVideoStreamInfo stream, VideoCodecFamily codec, bool showCodecDetails)
    {
        var quality = stream.VideoQuality.Label;
        var size = $"{stream.Size.MegaBytes:F1} MB";

        if (!showCodecDetails)
        {
            // Keep the default view clean; only surface the codec tag when a resolution is AV1-only (e.g. 1440p/4K).
            if (codec == VideoCodecFamily.Av1)
                return $"{quality} · AV1 ({size})";

            return $"{quality} ({size})";
        }

        return codec switch
        {
            VideoCodecFamily.H264 => $"{quality} · H.264 ({size})",
            VideoCodecFamily.Av1 => $"{quality} · AV1 ({size})",
            VideoCodecFamily.Hevc => $"{quality} · HEVC ({size})",
            VideoCodecFamily.Vp9 => $"{quality} · VP9 ({size})",
            _ => $"{quality} ({size})"
        };
    }
}
