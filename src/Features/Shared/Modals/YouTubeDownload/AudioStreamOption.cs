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
    /// Deduplicates near-identical bitrate/codec pairs and orders native MP4 (AAC) streams first
    /// so the default selection muxes cleanly into the final MP4 container without re-encoding.
    /// </summary>
    public static IReadOnlyList<AudioStreamOption> BuildOptions(IEnumerable<IAudioStreamInfo> streams)
    {
        var deduplicated = new List<IAudioStreamInfo>();

        foreach (var codecGroup in streams.GroupBy(s => ClassifyCodec(s.AudioCodec)))
        {
            IAudioStreamInfo? lastKept = null;
            foreach (var stream in codecGroup
                .OrderByDescending(s => s.Bitrate)
                .ThenByDescending(s => s.Size))
            {
                if (lastKept != null
                    && lastKept.Bitrate.KiloBitsPerSecond - stream.Bitrate.KiloBitsPerSecond <= _duplicateBitrateToleranceKbps)
                    continue;

                deduplicated.Add(stream);
                lastKept = stream;
            }
        }

        return deduplicated
            .OrderByDescending(s => s.Container == Container.Mp4)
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

    private static string GetCodecDisplayName(AudioCodecFamily codec, string fallbackContainer) => codec switch
    {
        AudioCodecFamily.Aac => "AAC",
        AudioCodecFamily.Opus => "Opus",
        AudioCodecFamily.Vorbis => "Vorbis",
        _ => fallbackContainer.ToUpperInvariant()
    };
}
