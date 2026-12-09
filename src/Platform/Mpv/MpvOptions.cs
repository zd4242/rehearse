using System.Globalization;
using Rehearse.Features.Shared;

namespace Rehearse.Platform.Mpv;

/// <summary>
/// Pure option and command formatting helpers for libmpv, using invariant culture so
/// numeric arguments are always formatted with '.' regardless of OS locale.
/// </summary>
public static class MpvOptions
{
    public static IReadOnlyList<(string Name, string Value)> DefaultPlayerOptions { get; } =
    [
        ("vo", "libmpv"),
        ("hwdec", "auto-copy"),
        ("keep-open", "yes"),
        ("volume-max", FormatNumber(PlaybackDefaults.BoostedMaxVolume)),
        ("audio-pitch-correction", "yes"),
        ("af", $"scaletempo2=min-speed={FormatNumber(PlaybackDefaults.MinPlaybackRate)}"),
        ("hr-seek", "yes"),
        ("hr-seek-framedrop", "no"),
        ("osd-level", "0"),
        ("osc", "no"),
        ("input-default-bindings", "no"),
        ("input-vo-keyboard", "no"),
        ("sub-auto", "no"),
        ("ytdl", "no"),
    ];

    public static string FormatSeconds(TimeSpan time)
    {
        var seconds = Math.Max(0, time.TotalSeconds);
        return seconds.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public static string FormatNumber(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string[] BuildSeekExactCommand(TimeSpan position) =>
        ["seek", FormatSeconds(position), "absolute+exact"];

    public static string[] BuildLoadFileCommand(string filePath) =>
        ["loadfile", filePath, "replace"];

    public static double ClampPlaybackRate(double rate) =>
        Math.Clamp(rate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.BoostedMaxPlaybackRate);

    public static double ClampVolume(double volume) =>
        Math.Clamp(volume, 0, PlaybackDefaults.BoostedMaxVolume);

    public static TimeSpan ClampPosition(TimeSpan time, TimeSpan duration)
    {
        var clamped = time < TimeSpan.Zero ? TimeSpan.Zero : time;
        if (duration > TimeSpan.Zero && clamped > duration)
            clamped = duration;

        return clamped;
    }
}
