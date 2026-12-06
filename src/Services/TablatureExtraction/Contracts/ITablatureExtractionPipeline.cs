using System.Threading;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction.Contracts;

public interface ITablatureExtractionPipeline
{
    /// <summary>
    /// Samples frames across the video and proposes where its tablature sits. Used to prefill the
    /// crop the user confirms before the full extraction.
    /// </summary>
    Task<TablatureScanResult> ScanAsync(
        string videoPath,
        TablatureScanOptions? options = null,
        IProgress<TablatureExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes a single frame at the given position, downscaled to at most <paramref name="maxWidth"/>,
    /// or returns null if the video has no frame there.
    /// </summary>
    Task<BgrImage?> ReadPreviewFrameAsync(
        string videoPath,
        double timestampSeconds,
        int maxWidth,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the video through the confirmed regions, then returns its tablature lines in playback
    /// order, cleaned of moving playheads and classified as unique or repeated.
    /// </summary>
    Task<IReadOnlyList<DeduplicatedTabLine>> ExtractAsync(
        string videoPath,
        TablatureExtractionRequest request,
        IProgress<TablatureExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stitches the lines at <paramref name="includedLineIndices"/> (their <c>Line.Index</c>) into
    /// pages. Repeats of an included line that were left out are recorded as its alternate occurrences.
    /// </summary>
    Task<IReadOnlyList<StitchedTablaturePage>> StitchPagesAsync(
        IReadOnlyList<DeduplicatedTabLine> lines,
        IReadOnlySet<int> includedLineIndices,
        PageStitchOptions? options = null,
        IProgress<TablatureExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
