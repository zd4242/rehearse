using System.Threading;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction.Contracts;

/// <summary>
/// Segments a stream of cropped video frames into distinct tablature line segments.
/// Designed as a pluggable seam so continuously scrolling ticker tabs can be added alongside
/// static swapping line extractors.
/// </summary>
public interface ITablatureLineExtractor
{
    Task<IReadOnlyList<ExtractedLineSegment>> ExtractSegmentsAsync(
        IAsyncEnumerable<VideoFrame> frames,
        IReadOnlyList<ImageRect> slotRectsInFrame,
        LineExtractionOptions? options = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Yields each segment as soon as it completes so callers can release its frames immediately
    /// instead of holding every segment's frames in memory until the end of the video.
    /// Segments arrive in completion order, not chronological order.
    /// </summary>
    IAsyncEnumerable<ExtractedLineSegment> ExtractSegmentsStreamAsync(
        IAsyncEnumerable<VideoFrame> frames,
        IReadOnlyList<ImageRect> slotRectsInFrame,
        LineExtractionOptions? options = null,
        CancellationToken cancellationToken = default);
}
