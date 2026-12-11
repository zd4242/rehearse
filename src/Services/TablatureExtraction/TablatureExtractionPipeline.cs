using System.Runtime.CompilerServices;
using System.Threading;
using Rehearse.Models;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

public sealed class TablatureExtractionPipeline(
    IVideoFrameStreamReader frameReader,
    ITablatureRegionDetector regionDetector,
    ITablatureLineExtractor lineExtractor,
    TemporalPlayheadCleaner cleaner,
    TablatureDeduplicator deduplicator,
    TablaturePageStitcher stitcher,
    ILoggingService? loggingService = null,
    TablatureHorizontalOverlapMerger? overlapMerger = null) : ITablatureExtractionPipeline
{
    private readonly TablatureHorizontalOverlapMerger _overlapMerger = overlapMerger ?? new TablatureHorizontalOverlapMerger();
    public async Task<TablatureScanResult> ScanAsync(
        string videoPath,
        TablatureScanOptions? options = null,
        IProgress<TablatureExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var opts = options ?? new TablatureScanOptions();
        var video = await frameReader.ProbeAsync(videoPath, cancellationToken).ConfigureAwait(false);

        var end = Math.Min(opts.EndSeconds ?? video.DurationSeconds, video.DurationSeconds);
        var rangeSeconds = end - opts.StartSeconds;
        if (rangeSeconds <= 0)
            throw new InvalidOperationException("The chosen time range is empty.");

        var sampleCount = Math.Max(1, opts.SampleCount);
        var request = new FrameStreamRequest(
            StartSeconds: opts.StartSeconds,
            EndSeconds: end,
            FramesPerSecond: sampleCount / rangeSeconds,
            SourceWidth: video.Width,
            SourceHeight: video.Height,
            ScaleToWidth: opts.SampleMaxWidth);

        var samples = new List<VideoFrame>(sampleCount);
        await foreach (var frame in frameReader.ReadFramesAsync(videoPath, request, cancellationToken).ConfigureAwait(false))
        {
            samples.Add(frame);
            progress?.Report(new TablatureExtractionProgress(
                TablatureExtractionStage.Scanning,
                Math.Min(1.0, (double)samples.Count / sampleCount)));
        }

        var proposal = await regionDetector.DetectAsync(samples, cancellationToken).ConfigureAwait(false);
        var scale = samples.Count > 0 ? (double)video.Width / samples[0].Image.Width : 1.0;

        return new TablatureScanResult(video, ScaleProposal(proposal, scale, video.Width, video.Height));
    }

    public async Task<BgrImage?> ReadPreviewFrameAsync(
        string videoPath,
        double timestampSeconds,
        int maxWidth,
        CancellationToken cancellationToken = default)
    {
        var video = await frameReader.ProbeAsync(videoPath, cancellationToken).ConfigureAwait(false);
        var start = Math.Clamp(timestampSeconds, 0, Math.Max(0, video.DurationSeconds - 0.1));
        var request = new FrameStreamRequest(
            StartSeconds: start,
            EndSeconds: start + 1.0,
            FramesPerSecond: 1.0,
            SourceWidth: video.Width,
            SourceHeight: video.Height,
            ScaleToWidth: maxWidth);

        await foreach (var frame in frameReader.ReadFramesAsync(videoPath, request, cancellationToken).ConfigureAwait(false))
            return frame.Image;

        return null;
    }

    public async Task<IReadOnlyList<DeduplicatedTabLine>> ExtractAsync(
        string videoPath,
        TablatureExtractionRequest request,
        IProgress<TablatureExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var video = await frameReader.ProbeAsync(videoPath, cancellationToken).ConfigureAwait(false);
        var end = Math.Min(request.EndSeconds ?? video.DurationSeconds, video.DurationSeconds);

        // Both slots are read as one crop so each frame is decoded only once.
        var slots = new List<ImageRect> { request.PrimaryRect.Clamp(video.Width, video.Height) };
        if (request.SecondaryRect is { } secondary)
            slots.Add(secondary.Clamp(video.Width, video.Height));

        var crop = slots.Aggregate(ImageRect.Union);
        if (crop.IsEmpty)
            throw new InvalidOperationException("The tablature region is empty.");

        loggingService?.Information(
            $"[TabExtract] Start: video={video.Width}x{video.Height} ({video.DurationSeconds:F1}s), range=[{request.StartSeconds:F1}..{end:F1}s], crop=({crop.X},{crop.Y},{crop.Width},{crop.Height}), fps={request.FramesPerSecond}");

        var slotsInCrop = slots
            .Select(s => new ImageRect(s.X - crop.X, s.Y - crop.Y, s.Width, s.Height))
            .ToList();

        var frames = frameReader.ReadFramesAsync(
            videoPath,
            new FrameStreamRequest(request.StartSeconds, end, request.FramesPerSecond, video.Width, video.Height, crop),
            cancellationToken);

        var cleaned = new List<CleanedTabLine>();
        var reportedFrames = ReportingProgress(frames, request.StartSeconds, end, progress, cancellationToken);

        // Each segment is cleaned as it completes so its raw frames can be freed right away.
        await foreach (var segment in lineExtractor
                           .ExtractSegmentsStreamAsync(reportedFrames, slotsInCrop, request.LineOptions, cancellationToken)
                           .ConfigureAwait(false))
        {
            var line = await Task.Run(() => cleaner.CleanSegment(segment, cleaned.Count), cancellationToken)
                .ConfigureAwait(false);

            if (line != null)
                cleaned.Add(line);
        }

        progress?.Report(new TablatureExtractionProgress(TablatureExtractionStage.Deduplicating, 0));

        var ordered = await Task.Run(() =>
        {
            var chronological = OrderChronologically(cleaned);
            var trimmed = TemporalPlayheadCleaner.TrimConsistently(chronological);
            var merged = _overlapMerger.MergeOverlappingLines(trimmed);
            if (merged.Count != trimmed.Count)
                loggingService?.Information($"[TabExtract] Merged overlapping scroll: {trimmed.Count} -> {merged.Count} lines");

            if (!ReferenceEquals(merged, trimmed))
                merged = TemporalPlayheadCleaner.TrimConsistently(merged);

            return deduplicator.Deduplicate(merged);
        }, cancellationToken).ConfigureAwait(false);

        progress?.Report(new TablatureExtractionProgress(TablatureExtractionStage.Deduplicating, 1));
        return ordered;
    }

    public Task<IReadOnlyList<StitchedTablaturePage>> StitchPagesAsync(
        IReadOnlyList<DeduplicatedTabLine> lines,
        IReadOnlySet<int> includedLineIndices,
        PageStitchOptions? options = null,
        IProgress<TablatureExtractionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            progress?.Report(new TablatureExtractionProgress(TablatureExtractionStage.Stitching, 0));

            var included = lines
                .Where(l => includedLineIndices.Contains(l.Line.Index))
                .Select(l => l.Line)
                .ToList();

            var alternates = BuildAlternateOccurrences(lines, includedLineIndices);
            var pages = stitcher.StitchPages(included, options, alternates);

            progress?.Report(new TablatureExtractionProgress(TablatureExtractionStage.Stitching, 1));
            return pages;
        }, cancellationToken);
    }

    /// <summary>
    /// Lines in playback order with indexes renumbered to match, since cleaning happens in the
    /// order segments finish rather than the order they begin playing.
    /// </summary>
    public static List<CleanedTabLine> OrderChronologically(IEnumerable<CleanedTabLine> lines)
    {
        return lines
            .OrderBy(l => l.ActiveStartSeconds)
            .ThenBy(l => l.StartSeconds)
            .ThenBy(l => l.SlotIndex)
            .Select((line, index) => line with { Index = index })
            .ToList();
    }

    /// <summary>
    /// For each repeated group, the repeats left out of the pages are attached to the group's first
    /// included line, so a later playback of the same tablature can still find its page.
    /// </summary>
    public static IReadOnlyDictionary<int, List<TablatureTimeRange>> BuildAlternateOccurrences(
        IReadOnlyList<DeduplicatedTabLine> lines,
        IReadOnlySet<int> includedLineIndices)
    {
        var alternates = new Dictionary<int, List<TablatureTimeRange>>();

        foreach (var group in lines.GroupBy(l => l.MatchGroupId))
        {
            var firstIncluded = group.FirstOrDefault(l => includedLineIndices.Contains(l.Line.Index));
            if (firstIncluded == null)
                continue;

            var omitted = group
                .Where(l => !includedLineIndices.Contains(l.Line.Index))
                .Select(l => new TablatureTimeRange(
                    l.Line.ActiveStartSeconds > 0 ? l.Line.ActiveStartSeconds : l.Line.StartSeconds,
                    l.Line.ActiveEndSeconds ?? l.Line.EndSeconds))
                .ToList();

            if (omitted.Count > 0)
                alternates[firstIncluded.Line.Index] = omitted;
        }

        return alternates;
    }

    public static TablatureRegionProposal ScaleProposal(TablatureRegionProposal proposal, double scale, int width, int height)
    {
        if (!proposal.Found || Math.Abs(scale - 1.0) < 1e-9)
            return proposal;

        ImageRect Scale(ImageRect r) => new ImageRect(
            (int)Math.Round(r.X * scale),
            (int)Math.Round(r.Y * scale),
            (int)Math.Round(r.Width * scale),
            (int)Math.Round(r.Height * scale)).Clamp(width, height);

        return proposal with
        {
            TabOnlyRect = Scale(proposal.TabOnlyRect),
            FullSystemRect = proposal.FullSystemRect is { } full ? Scale(full) : null,
            SecondaryTabRect = proposal.SecondaryTabRect is { } secondary ? Scale(secondary) : null,
            SecondaryFullSystemRect = proposal.SecondaryFullSystemRect is { } secondaryFull ? Scale(secondaryFull) : null
        };
    }

    private static async IAsyncEnumerable<VideoFrame> ReportingProgress(
        IAsyncEnumerable<VideoFrame> frames,
        double startSeconds,
        double endSeconds,
        IProgress<TablatureExtractionProgress>? progress,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var span = Math.Max(0.001, endSeconds - startSeconds);

        await foreach (var frame in frames.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            progress?.Report(new TablatureExtractionProgress(
                TablatureExtractionStage.Extracting,
                Math.Clamp((frame.TimestampSeconds - startSeconds) / span, 0, 1)));

            yield return frame;
        }
    }
}
