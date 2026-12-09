using System.Runtime.CompilerServices;
using System.Threading;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Services.TablatureExtraction;

/// <summary>
/// Extracts contiguous tablature line segments from static page-flipping videos (both single-line
/// and 2-line alternating layouts) using playhead-invariant ink-stroke IoU.
/// </summary>
public sealed class StaticSwappingLineExtractor(
    StaffCombRegionDetector regionDetector,
    ILoggingService? loggingService = null) : ITablatureLineExtractor
{
    private const int _signatureMaxWidth = 360;
    private const int _playheadPixelDiffThreshold = 12;
    private const double _playheadChangedPixelRatioThreshold = 0.01;

    public async Task<IReadOnlyList<ExtractedLineSegment>> ExtractSegmentsAsync(
        IAsyncEnumerable<VideoFrame> frames,
        IReadOnlyList<ImageRect> slotRectsInFrame,
        LineExtractionOptions? options = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var completedSegments = new List<ExtractedLineSegment>();

        await foreach (var segment in ExtractSegmentsStreamAsync(frames, slotRectsInFrame, options, cancellationToken)
                           .ConfigureAwait(false))
        {
            completedSegments.Add(segment);
        }

        progress?.Report(1.0);

        return OrderChronologically(completedSegments);
    }

    public static List<ExtractedLineSegment> OrderChronologically(IEnumerable<ExtractedLineSegment> segments)
    {
        // For 2-line alternating layouts, order by when playhead motion begins in each slot;
        // for single-line layouts, ActiveStartSeconds already aligns with StartSeconds.
        return segments
            .OrderBy(seg => seg.ActiveStartSeconds)
            .ThenBy(seg => seg.StartSeconds)
            .ThenBy(seg => seg.SlotIndex)
            .ToList();
    }

    public async IAsyncEnumerable<ExtractedLineSegment> ExtractSegmentsStreamAsync(
        IAsyncEnumerable<VideoFrame> frames,
        IReadOnlyList<ImageRect> slotRectsInFrame,
        LineExtractionOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (slotRectsInFrame.Count == 0)
            yield break;

        var opts = options ?? new LineExtractionOptions();
        var trackers = new SlotTracker[slotRectsInFrame.Count];
        for (var i = 0; i < slotRectsInFrame.Count; i++)
            trackers[i] = new SlotTracker(i, opts);

        var decodedFrames = 0;
        var presentFrames = 0;
        var emittedSegments = 0;
        var maxPresence = 0.0;
        string? sampleRejection = null;

        await foreach (var frame in frames.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            decodedFrames++;

            for (var s = 0; s < slotRectsInFrame.Count; s++)
            {
                var cropRect = slotRectsInFrame[s].Clamp(frame.Image.Width, frame.Image.Height);
                if (cropRect.IsEmpty)
                    continue;

                var cropped = frame.Image.Crop(cropRect);
                var gray = ImageProcessingPrimitives.ToGrayscale(cropped);
                var presence = regionDetector.EvaluateTabPresenceConfidence(gray, cropped.Width, cropped.Height);
                if (presence > maxPresence)
                    maxPresence = presence;

                if (presence < opts.PresenceConfidenceThreshold)
                {
                    // Sample a mid-video frame (past intros/fades) so diagnostics reflect actual tab frames.
                    if (decodedFrames == 150 || decodedFrames == 400 || (sampleRejection == null && decodedFrames == 20))
                    {
                        var fullDiag = regionDetector.DiagnosePresence(gray, cropped.Width, cropped.Height);
                        var scaledGray = ImageProcessingPrimitives.DownsampleGray(gray, cropped.Width, cropped.Height, 1000, out var dsW, out var dsH);
                        var scaledDiag = regionDetector.DiagnosePresence(scaledGray, dsW, dsH);
                        sampleRejection = $"t={frame.TimestampSeconds:F1}s full=({fullDiag}) scaled=({scaledDiag})";
                    }

                    var flushed = trackers[s].HandleMissingFrame();
                    if (flushed != null)
                    {
                        emittedSegments++;
                        yield return flushed;
                    }

                    continue;
                }

                presentFrames++;
                var smallGray = ImageProcessingPrimitives.DownsampleGray(
                    gray, cropped.Width, cropped.Height, _signatureMaxWidth, out var sw, out var sh);
                var inkMask = ImageProcessingPrimitives.ComputeAdaptiveInkStrokeMask(smallGray, sw, sh);
                ImageProcessingPrimitives.SuppressTallVerticalLines(inkMask, sw, sh);
                var dilatedMask = ImageProcessingPrimitives.DilateBinaryMask(inkMask, sw, sh, radius: 1);
                var bgLuma = (byte)Math.Clamp(Math.Round(ImageProcessingPrimitives.EstimateBackgroundColor(cropped).Luma), 0, 255);
                var signature = new FrameSignature(sw, sh, smallGray, bgLuma, inkMask, dilatedMask);

                var emitted = trackers[s].HandleTabFrame(frame.TimestampSeconds, cropped, signature);
                if (emitted != null)
                {
                    emittedSegments++;
                    yield return emitted;
                }
            }
        }

        for (var s = 0; s < trackers.Length; s++)
        {
            var flushed = trackers[s].Flush();
            if (flushed != null)
            {
                emittedSegments++;
                yield return flushed;
            }
        }

        loggingService?.Information(
            $"[TabExtract] decoded={decodedFrames}, present={presentFrames} (maxPresence={maxPresence:F2}), segments={emittedSegments}" +
            (sampleRejection != null ? $", sampleRejection=({sampleRejection})" : string.Empty));
    }

    private sealed record FrameSignature(int Width, int Height, byte[] Gray, byte BgLuma, byte[] Mask, byte[] DilatedMask);

    private sealed class ActiveSegmentBuilder
    {
        public double StartSeconds { get; }
        public double EndSeconds { get; set; }
        public double? FirstMotionSeconds { get; set; }
        public double? LastMotionSeconds { get; set; }
        public FrameSignature ReferenceSignature { get; }
        public List<BgrImage> Frames { get; } = [];
        public List<double> FrameTimestamps { get; } = [];
        public BgrImage? PreviousFrame { get; set; }
        public int TotalObservedFrames { get; set; }

        public ActiveSegmentBuilder(double timestamp, BgrImage firstFrame, FrameSignature signature)
        {
            StartSeconds = timestamp;
            EndSeconds = timestamp;
            ReferenceSignature = signature;
            Frames.Add(firstFrame);
            FrameTimestamps.Add(timestamp);
            PreviousFrame = firstFrame;
            TotalObservedFrames = 1;
        }

        public void AddFrame(double timestamp, BgrImage frame, int maxFrames)
        {
            EndSeconds = timestamp;
            TotalObservedFrames++;

            if (PreviousFrame != null && HasPlayheadMotion(PreviousFrame, frame))
            {
                FirstMotionSeconds ??= timestamp;
                LastMotionSeconds = timestamp;
            }

            PreviousFrame = frame;

            if (Frames.Count < maxFrames)
            {
                Frames.Add(frame);
                FrameTimestamps.Add(timestamp);
            }
            else
            {
                // Keep evenly distributed coverage across the segment's lifetime without exceeding RAM bounds.
                var replaceIndex = (TotalObservedFrames - 1) % maxFrames;
                if (replaceIndex > 0)
                {
                    Frames[replaceIndex] = frame;
                    FrameTimestamps[replaceIndex] = timestamp;
                }
            }
        }

        public ExtractedLineSegment Build(int slotIndex)
        {
            return new ExtractedLineSegment(
                SlotIndex: slotIndex,
                StartSeconds: StartSeconds,
                EndSeconds: EndSeconds,
                ActiveStartSeconds: FirstMotionSeconds ?? StartSeconds,
                ActiveEndSeconds: LastMotionSeconds ?? EndSeconds,
                Frames: Frames,
                FrameTimestampsSeconds: FrameTimestamps);
        }

        private static bool HasPlayheadMotion(BgrImage prev, BgrImage curr)
        {
            if (prev.Width != curr.Width || prev.Height != curr.Height)
                return false;

            var a = prev.Pixels;
            var b = curr.Pixels;
            var step = 12; // Sample every 4th pixel (4 * 3 bytes) for speed.
            var changed = 0;
            var samples = 0;

            for (var i = 0; i + 2 < a.Length; i += step)
            {
                var maxDiff = Math.Max(
                    Math.Abs(a[i] - b[i]),
                    Math.Max(Math.Abs(a[i + 1] - b[i + 1]), Math.Abs(a[i + 2] - b[i + 2])));

                if (maxDiff >= _playheadPixelDiffThreshold)
                    changed++;

                samples++;
            }

            if (samples == 0)
                return false;

            return (double)changed / samples >= _playheadChangedPixelRatioThreshold;
        }
    }

    private sealed class SlotTracker(int slotIndex, LineExtractionOptions options)
    {
        private ActiveSegmentBuilder? _active;
        private ActiveSegmentBuilder? _pending;

        public ExtractedLineSegment? HandleMissingFrame()
        {
            _pending = null;
            return Flush();
        }

        public ExtractedLineSegment? HandleTabFrame(double timestamp, BgrImage frame, FrameSignature signature)
        {
            if (_active == null)
            {
                if (_pending == null)
                {
                    _pending = new ActiveSegmentBuilder(timestamp, frame, signature);
                    if (options.MinStableFrames <= 1)
                    {
                        _active = _pending;
                        _pending = null;
                    }

                    return null;
                }

                if (IsSameLine(_pending.ReferenceSignature, signature, options))
                {
                    _pending.AddFrame(timestamp, frame, options.MaxFramesPerSegment);
                    if (_pending.TotalObservedFrames >= options.MinStableFrames)
                    {
                        _active = _pending;
                        _pending = null;
                    }
                }
                else
                {
                    _pending = new ActiveSegmentBuilder(timestamp, frame, signature);
                }

                return null;
            }

            if (IsSameLine(_active.ReferenceSignature, signature, options))
            {
                _pending = null;
                _active.AddFrame(timestamp, frame, options.MaxFramesPerSegment);
                return null;
            }

            // Frame differs from active segment: debounce to ignore 1-frame dissolves or glitches.
            if (options.MinStableFrames <= 1)
            {
                var emitted = _active.Build(slotIndex);
                _active = new ActiveSegmentBuilder(timestamp, frame, signature);
                _pending = null;
                return emitted;
            }

            if (_pending == null)
            {
                _pending = new ActiveSegmentBuilder(timestamp, frame, signature);
                return null;
            }

            if (IsSameLine(_pending.ReferenceSignature, signature, options))
            {
                _pending.AddFrame(timestamp, frame, options.MaxFramesPerSegment);
                if (_pending.TotalObservedFrames >= options.MinStableFrames)
                {
                    var emitted = _active.Build(slotIndex);
                    _active = _pending;
                    _pending = null;
                    return emitted;
                }
            }
            else
            {
                _pending = new ActiveSegmentBuilder(timestamp, frame, signature);
            }

            return null;
        }

        public ExtractedLineSegment? Flush()
        {
            if (_active == null)
                return null;

            var result = _active.TotalObservedFrames >= options.MinStableFrames
                ? _active.Build(slotIndex)
                : null;

            _active = null;
            _pending = null;
            return result;
        }

        private static bool IsSameLine(FrameSignature a, FrameSignature b, LineExtractionOptions opts)
        {
            if (a.Width != b.Width || a.Height != b.Height)
                return false;

            var iou = ImageProcessingPrimitives.ComputeDilatedMaskIoU(
                a.Mask, a.DilatedMask, b.Mask, b.DilatedMask, a.Width, a.Height);
            if (iou < opts.TransitionSimilarityThreshold)
                return false;

            // Compare grayscale ink contrast across 4 horizontal quarters so two lines sharing
            // similar beat/chord layouts (or differing in only 1-2 measures) still split cleanly.
            var quarters = 4;
            var quarterW = Math.Max(1, a.Width / quarters);
            var minQuarterNcc = 1.0;

            for (var q = 0; q < quarters; q++)
            {
                var x0 = q * quarterW;
                var x1 = q == quarters - 1 ? a.Width : (q + 1) * quarterW;

                double dot = 0;
                double normA = 0;
                double normB = 0;
                var activePixels = 0;

                for (var y = 0; y < a.Height; y++)
                {
                    var row = y * a.Width;
                    for (var x = x0; x < x1; x++)
                    {
                        var idx = row + x;
                        if (a.Mask[idx] == 0 && b.Mask[idx] == 0)
                            continue;

                        activePixels++;
                        var valA = Math.Abs(a.Gray[idx] - a.BgLuma);
                        var valB = Math.Abs(b.Gray[idx] - b.BgLuma);
                        dot += valA * valB;
                        normA += valA * valA;
                        normB += valB * valB;
                    }
                }

                if (activePixels < 10)
                    continue;

                var denom = Math.Sqrt(normA * normB);
                var qNcc = denom > 1e-6 ? dot / denom : 1.0;
                if (qNcc < minQuarterNcc)
                    minQuarterNcc = qNcc;
            }

            return minQuarterNcc >= opts.TransitionInkNccThreshold;
        }
    }
}
