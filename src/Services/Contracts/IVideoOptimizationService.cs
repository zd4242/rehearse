using System.Threading;
using Rehearse.Enums;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Models.Storage;
using YoutubeExplode.Videos.Streams;

namespace Rehearse.Services.Contracts;

public enum VideoOptimizationOutcome
{
    Succeeded,
    SkippedNotSmaller,
    Cancelled,
    Failed
}

public sealed record VideoOptimizationResult(
    VideoOptimizationOutcome Outcome,
    long OldBytes,
    long NewBytes,
    string? Message = null)
{
    public long BytesSaved => Outcome == VideoOptimizationOutcome.Succeeded ? Math.Max(0, OldBytes - NewBytes) : 0;
}

public sealed record BatchOptimizeItem(
    Song Song,
    LocalVideoMedia Media,
    string? YouTubeUrl,
    long CurrentBytes,
    string DisplayTitle);

public sealed record BatchOptimizeProgress(
    int CurrentIndex,
    int TotalCount,
    string CurrentVideoTitle,
    string StatusText,
    double CurrentVideoPercent,
    long TotalBytesSavedSoFar);

public sealed record BatchOptimizeSummary(
    int OptimizedCount,
    int SkippedCount,
    int FailedCount,
    bool WasCancelled,
    long TotalBytesSaved);

public interface IVideoOptimizationService
{
    Task<VideoOptimizationResult> ReplaceFromYouTubeAsync(
        Song song,
        LocalVideoMedia localVideo,
        string youTubeUrl,
        IVideoStreamInfo videoStream,
        IAudioStreamInfo audioStream,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    Task<VideoOptimizationResult> TranscodeLocallyAsync(
        Song song,
        LocalVideoMedia localVideo,
        int? maxHeight,
        VideoTranscodePreset preset,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    Task<BatchOptimizeSummary> OptimizeBatchAsync(
        IReadOnlyList<BatchOptimizeItem> items,
        int maxHeight,
        VideoTranscodePreset preset,
        Func<Guid, Task>? prepareForSongModificationAsync = null,
        IProgress<BatchOptimizeProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
