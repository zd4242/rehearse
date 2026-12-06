using YoutubeExplode.Videos.Streams;

namespace Rehearse.Features.Shared.Modals.YouTubeDownload;

public enum AudioCodecFamily
{
    Aac,
    Opus,
    Vorbis,
    Other
}

public sealed record AudioStreamOption(
    IAudioStreamInfo Stream,
    AudioCodecFamily CodecFamily,
    string DisplayLabel,
    string ShortLabel)
{
    public static AudioCodecFamily ClassifyCodec(string? audioCodec)
    {
        if (string.IsNullOrWhiteSpace(audioCodec))
            return AudioCodecFamily.Other;

        if (audioCodec.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase))
            return AudioCodecFamily.Aac;

        if (audioCodec.StartsWith("opus", StringComparison.OrdinalIgnoreCase))
            return AudioCodecFamily.Opus;

        if (audioCodec.StartsWith("vorbis", StringComparison.OrdinalIgnoreCase))
            return AudioCodecFamily.Vorbis;

        return AudioCodecFamily.Other;
    }

    private const double _duplicateBitrateToleranceKbps = 5.0;

    /// <summary>
    /// Detects YouTube's "Stable Volume" (Dynamic Range Compression) audio streams,
    /// which boost quiet passages and can noticeably raise background noise on music recordings.
    /// </summary>
    public static bool IsDrcStream(IAudioStreamInfo stream)
    {
        if (string.IsNullOrEmpty(stream.Url))
            return false;

        var decoded = Uri.UnescapeDataString(stream.Url);
        return decoded.Contains("xtags=drc=1", StringComparison.OrdinalIgnoreCase)
            || decoded.Contains(":drc=1", StringComparison.OrdinalIgnoreCase)
            || decoded.Contains("&drc=1", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Deduplicates near-identical bitrate/codec pairs (always preferring unaltered non-DRC streams
    /// over YouTube's "Stable Volume" DRC tracks) and orders by quality descending, preferring Opus
    /// (YouTube's highest-quality 48 kHz audio tier) when bitrates are comparable.
    /// </summary>
    public static IReadOnlyList<AudioStreamOption> BuildOptions(IEnumerable<IAudioStreamInfo> streams)
    {
        var deduplicated = new List<IAudioStreamInfo>();

        foreach (var codecGroup in streams.GroupBy(s => ClassifyCodec(s.AudioCodec)))
        {
            var keptForCodec = new List<IAudioStreamInfo>();

            // Process non-DRC streams first so a slightly higher-bitrate DRC track never shadows
            // the clean, uncompressed stream at the same bitrate tier.
            foreach (var stream in codecGroup
                .OrderBy(IsDrcStream)
                .ThenByDescending(s => s.Bitrate)
                .ThenByDescending(s => s.Size))
            {
                var isDuplicate = keptForCodec.Any(kept =>
                    Math.Abs(kept.Bitrate.KiloBitsPerSecond - stream.Bitrate.KiloBitsPerSecond) <= _duplicateBitrateToleranceKbps);

                if (isDuplicate)
                    continue;

                keptForCodec.Add(stream);
            }

            deduplicated.AddRange(keptForCodec);
        }

        return deduplicated
            .OrderByDescending(s => (int)Math.Round(s.Bitrate.KiloBitsPerSecond / 10.0))
            .ThenBy(s => GetCodecPriority(ClassifyCodec(s.AudioCodec)))
            .ThenByDescending(s => s.Bitrate)
            .Select(s =>
            {
                var codec = ClassifyCodec(s.AudioCodec);
                var kbps = (int)Math.Round(s.Bitrate.KiloBitsPerSecond);
                var codecName = GetCodecDisplayName(codec, s.Container.Name);
                var size = $"{s.Size.MegaBytes:F1} MB";
                return new AudioStreamOption(
                    s,
                    codec,
                    $"{kbps} kbps · {codecName} ({size})",
                    $"{kbps} kbps {codecName}");
            })
            .ToList();
    }

    private static int GetCodecPriority(AudioCodecFamily codec) => codec switch
    {
        AudioCodecFamily.Opus => 0,
        AudioCodecFamily.Aac => 1,
        AudioCodecFamily.Vorbis => 2,
        _ => 3
    };

    private static string GetCodecDisplayName(AudioCodecFamily codec, string fallbackContainer) => codec switch
    {
        AudioCodecFamily.Aac => "AAC",
        AudioCodecFamily.Opus => "Opus",
        AudioCodecFamily.Vorbis => "Vorbis",
        _ => fallbackContainer.ToUpperInvariant()
    };
}
