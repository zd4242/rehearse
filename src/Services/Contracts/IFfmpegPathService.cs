using System.Threading;

namespace Rehearse.Services.Contracts;

public enum FfmpegSource
{
    NotFound,
    Custom,
    Bundled,
    SystemPath
}

/// <param name="Source">Where ffmpeg was found; ffprobe is looked for in the same places and normally sits beside it.</param>
public sealed record FfmpegStatus(
    bool IsFfmpegAvailable,
    bool IsFfprobeAvailable,
    FfmpegSource Source,
    string? FfmpegPath,
    string? FfprobePath,
    string? VersionLine)
{
    public bool IsAvailable => IsFfmpegAvailable && IsFfprobeAvailable;
}

/// <summary>Finds the FFmpeg tools: the folder chosen in settings, the copy bundled with the app, or the system PATH.</summary>
public interface IFfmpegPathService
{
    /// <summary>The ffmpeg to run: a full path when one was found, otherwise the bare name for the OS to look up.</summary>
    string FfmpegPath { get; }

    string FfprobePath { get; }

    /// <summary>The folder holding the tools, for libraries that take a folder; empty when they come from the PATH.</summary>
    string BinaryFolder { get; }

    Task<FfmpegStatus> CheckStatusAsync(CancellationToken cancellationToken = default);
}
