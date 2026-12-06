namespace Rehearse.Models.Storage;

public sealed record VideoTechnicalMetadata(
    int Width,
    int Height,
    double? FrameRate,
    string? VideoCodec,
    string? AudioCodec,
    int? AudioBitrateKbps,
    double? DurationSeconds,
    long SourceFileLength,
    long SourceLastWriteUtcTicks)
{
    public int EffectiveHeight => Math.Max(0, Height);

    public string QualityLabel => FormatQualityLabel(Width, Height, FrameRate);

    public string FormatAudioSummary()
    {
        var codec = NormalizeAudioCodecDisplay(AudioCodec);
        if (AudioBitrateKbps is > 0 && !string.IsNullOrEmpty(codec))
            return $"{AudioBitrateKbps} kbps {codec}";

        if (!string.IsNullOrEmpty(codec))
            return codec;

        if (AudioBitrateKbps is > 0)
            return $"{AudioBitrateKbps} kbps";

        return string.Empty;
    }

    public string FormatVideoCodecDisplay() => NormalizeVideoCodecDisplay(VideoCodec);

    public static string FormatQualityLabel(int width, int height, double? frameRate)
    {
        if (height <= 0 && width <= 0)
            return "Unknown";

        var resolutionLabel = GetResolutionBucket(width, height) switch
        {
            >= 2160 => "4K",
            var p when p > 0 => $"{p}p",
            _ => $"{height}p"
        };

        if (frameRate is >= 48)
        {
            var roundedFps = (int)Math.Round(frameRate.Value);
            return $"{resolutionLabel}{roundedFps}";
        }

        return resolutionLabel;
    }

    public static int GetResolutionBucket(int width, int height)
    {
        // Standardize slightly non-16:9 heights (e.g. cinemascope 1920x800 -> 1080p) using the
        // larger of height or 16:9-equivalent height from width so standard tiers classify cleanly.
        var effective = Math.Max(height, (int)Math.Round(width * 9.0 / 16.0));
        if (effective >= 2000)
            return 2160;
        if (effective >= 1350)
            return 1440;
        if (effective >= 1000)
            return 1080;
        if (effective >= 680)
            return 720;
        if (effective >= 440)
            return 480;
        if (effective >= 320)
            return 360;
        if (effective >= 200)
            return 240;

        return Math.Max(height, 0);
    }

    public static string NormalizeVideoCodecDisplay(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec))
            return string.Empty;

        var c = codec.Trim().ToLowerInvariant();
        if (c is "h264" || c.StartsWith("avc1") || c.StartsWith("avc3"))
            return "H.264";
        if (c is "hevc" or "h265" || c.StartsWith("hev1") || c.StartsWith("hvc1"))
            return "HEVC";
        if (c is "vp9" || c.StartsWith("vp09"))
            return "VP9";
        if (c is "av1" || c.StartsWith("av01"))
            return "AV1";

        return codec.Trim().ToUpperInvariant();
    }

    public static string NormalizeAudioCodecDisplay(string? codec)
    {
        if (string.IsNullOrWhiteSpace(codec))
            return string.Empty;

        var c = codec.Trim().ToLowerInvariant();
        if (c is "aac" || c.StartsWith("mp4a"))
            return "AAC";
        if (c.Contains("opus"))
            return "Opus";
        if (c.Contains("vorbis"))
            return "Vorbis";
        if (c is "mp3")
            return "MP3";
        if (c is "flac")
            return "FLAC";

        return codec.Trim().ToUpperInvariant();
    }
}
