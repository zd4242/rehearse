using System.Runtime.CompilerServices;
using System.Threading;
using Rehearse.Models;
using Rehearse.Services.TablatureExtraction;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Tests.TablatureExtraction;

public class TablatureExtractionPipelineTests
{
    private const int _width = 800;
    private const int _height = 540;
    private static readonly ImageRect _tabRect = new(40, 368, 720, 114);

    [Fact]
    public async Task ScanAsync_FindsTabInSourceCoordinatesAndSamplesWithinRange()
    {
        var reader = new FakeFrameReader(_width, _height, duration: 12,
        [
            Frame(2, SyntheticTabFrameBuilder.PatternA),
            Frame(6, SyntheticTabFrameBuilder.PatternA),
            Frame(10, SyntheticTabFrameBuilder.PatternB)
        ]);
        var pipeline = CreatePipeline(reader);

        var result = await pipeline.ScanAsync("video.mp4", new TablatureScanOptions(StartSeconds: 0, SampleCount: 3));

        Assert.True(result.Proposal.Found);
        Assert.Equal((_width, _height), (result.Video.Width, result.Video.Height));
        Assert.True(result.Proposal.TabOnlyRect.Y >= 340);
        Assert.Equal(3.0 / 12, reader.LastRequest!.FramesPerSecond, precision: 6);
        Assert.Equal(12.0, reader.LastRequest.EndSeconds);
        Assert.Null(reader.LastRequest.Crop);
    }

    [Fact]
    public async Task ScanAsync_EmptyTimeRange_Throws()
    {
        var pipeline = CreatePipeline(new FakeFrameReader(_width, _height, duration: 10, []));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            pipeline.ScanAsync("video.mp4", new TablatureScanOptions(StartSeconds: 10)));
    }

    [Fact]
    public void ScaleProposal_MapsRectsBackToSourcePixelsAndClamps()
    {
        var proposal = TablatureRegionProposal.NotFound with
        {
            Found = true,
            LayoutMode = TablatureLayoutMode.SingleLine,
            TabOnlyRect = new ImageRect(20, 100, 360, 60),
            FullSystemRect = new ImageRect(20, 40, 360, 120),
            SecondaryTabRect = null
        };

        var scaled = TablatureExtractionPipeline.ScaleProposal(proposal, 2.0, 700, 300);

        Assert.Equal(new ImageRect(40, 200, 700 - 40, 100), scaled.TabOnlyRect);
        Assert.Equal(new ImageRect(40, 80, 700 - 40, 220), scaled.FullSystemRect);
        Assert.Null(scaled.SecondaryTabRect);
    }

    [Fact]
    public async Task ExtractAsync_ReadsOnlyTheCroppedRegionAndReturnsLinesInPlaybackOrderWithRepeatsFlagged()
    {
        var reader = new FakeFrameReader(_width, _height, duration: 14, BuildThreeLineVideo());
        var pipeline = CreatePipeline(reader);
        var progress = new List<TablatureExtractionProgress>();

        var lines = await pipeline.ExtractAsync(
            "video.mp4",
            new TablatureExtractionRequest(_tabRect),
            new SyncProgress(progress));

        Assert.Equal(_tabRect, reader.LastRequest!.Crop);
        Assert.Equal(3, lines.Count);
        Assert.Equal(new[] { 0, 1, 2 }, lines.Select(l => l.Line.Index).ToArray());
        Assert.Equal(new[] { 0.0, 4.0, 8.0 }, lines.Select(l => l.Line.StartSeconds).ToArray());

        Assert.Equal(DuplicateClassification.Unique, lines[0].Classification);
        Assert.Equal(DuplicateClassification.Unique, lines[1].Classification);
        Assert.Equal(DuplicateClassification.MusicalRepeat, lines[2].Classification);
        Assert.Equal(0, lines[2].MatchesLineIndex);

        Assert.Contains(progress, p => p.Stage == TablatureExtractionStage.Extracting && p.Fraction > 0.5);
        Assert.Equal(TablatureExtractionStage.Deduplicating, progress[^1].Stage);
        Assert.Equal(1.0, progress[^1].Fraction);
    }

    [Fact]
    public async Task ExtractAsync_Cancelled_StopsWithoutResult()
    {
        var pipeline = CreatePipeline(new FakeFrameReader(_width, _height, duration: 14, BuildThreeLineVideo()));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pipeline.ExtractAsync("video.mp4", new TablatureExtractionRequest(_tabRect), cancellationToken: cts.Token));
    }

    [Fact]
    public async Task StitchPagesAsync_IncludesOnlyChosenLinesAndRecordsOmittedRepeatsAsAlternates()
    {
        var pipeline = CreatePipeline(new FakeFrameReader(_width, _height, duration: 14, BuildThreeLineVideo()));
        var lines = await pipeline.ExtractAsync("video.mp4", new TablatureExtractionRequest(_tabRect));

        var pages = await pipeline.StitchPagesAsync(lines, new HashSet<int> { 0, 1 });

        var page = Assert.Single(pages);
        Assert.Equal(2, page.LineSyncInfos.Count);

        var firstLine = page.LineSyncInfos[0];
        Assert.Equal(0.0, firstLine.StartSeconds);
        var alternate = Assert.Single(firstLine.AlternateOccurrences!);
        Assert.Equal(8.0, alternate.StartSeconds);
        Assert.Null(page.LineSyncInfos[1].AlternateOccurrences);
    }

    [Fact]
    public void BuildAlternateOccurrences_AttachesOmittedRepeatsToFirstIncludedLineOfTheGroup()
    {
        var image = new BgrImage(1, 1, new byte[3]);
        DeduplicatedTabLine Line(int index, int group, double start) => new(
            new CleanedTabLine(index, 0, start, start + 1, image, image, false, default, [], null, start),
            group, null, 1.0, DuplicateClassification.Unique, true);

        var lines = new[]
        {
            Line(0, group: 0, start: 0),
            Line(1, group: 1, start: 10),
            Line(2, group: 0, start: 20),
            Line(3, group: 0, start: 30)
        };

        var alternates = TablatureExtractionPipeline.BuildAlternateOccurrences(lines, new HashSet<int> { 0, 1, 3 });

        Assert.Equal(new[] { 0 }, alternates.Keys.ToArray());
        Assert.Equal(20.0, Assert.Single(alternates[0]).StartSeconds);
    }

    [Fact]
    public void OrderChronologically_SortsByPlaybackStartAndRenumbers()
    {
        var image = new BgrImage(1, 1, new byte[3]);
        CleanedTabLine Line(int index, double active) =>
            new(index, 0, active, active + 1, image, image, false, default, [], null, active);

        var ordered = TablatureExtractionPipeline.OrderChronologically([Line(0, 9), Line(1, 3), Line(2, 6)]);

        Assert.Equal(new[] { 3.0, 6.0, 9.0 }, ordered.Select(l => l.ActiveStartSeconds).ToArray());
        Assert.Equal(new[] { 0, 1, 2 }, ordered.Select(l => l.Index).ToArray());
    }

    private static TablatureExtractionPipeline CreatePipeline(IVideoFrameStreamReader reader)
    {
        var detector = new StaffCombRegionDetector();
        return new TablatureExtractionPipeline(
            reader,
            detector,
            new StaticSwappingLineExtractor(detector),
            new TemporalPlayheadCleaner(detector),
            new TablatureDeduplicator(),
            new TablaturePageStitcher());
    }

    private static (double Timestamp, BgrImage Image) Frame(
        double timestamp,
        IReadOnlyList<SyntheticTabFrameBuilder.FretNote> pattern,
        double? playhead = null)
    {
        var image = SyntheticTabFrameBuilder.RenderTutorialFrame(
            _width,
            _height,
            darkMode: false,
            pattern,
            includeFretboardDistractor: false,
            includeStandardNotation: false,
            verticalPlayheadXRatio: playhead);

        return (timestamp, image);
    }

    // Line A, then B, then A again, each shown for three samples with a sweeping playhead.
    private static List<(double Timestamp, BgrImage Image)> BuildThreeLineVideo()
    {
        var frames = new List<(double, BgrImage)>();
        (double Start, IReadOnlyList<SyntheticTabFrameBuilder.FretNote> Pattern)[] lines =
        [
            (0, SyntheticTabFrameBuilder.PatternA),
            (4, SyntheticTabFrameBuilder.PatternB),
            (8, SyntheticTabFrameBuilder.PatternA)
        ];

        foreach (var (start, pattern) in lines)
        {
            frames.Add(Frame(start, pattern, 0.2));
            frames.Add(Frame(start + 1, pattern, 0.5));
            frames.Add(Frame(start + 2, pattern, 0.8));
        }

        return frames;
    }

    private sealed class SyncProgress(List<TablatureExtractionProgress> sink) : IProgress<TablatureExtractionProgress>
    {
        public void Report(TablatureExtractionProgress value) => sink.Add(value);
    }

    /// <summary>
    /// Serves pre-rendered full frames, applying the request's range and crop the way FFmpeg would.
    /// </summary>
    private sealed class FakeFrameReader(
        int width,
        int height,
        double duration,
        IReadOnlyList<(double Timestamp, BgrImage Image)> frames) : IVideoFrameStreamReader
    {
        public FrameStreamRequest? LastRequest { get; private set; }

        public Task<VideoStreamProbe> ProbeAsync(string videoPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new VideoStreamProbe(width, height, duration));

        public async IAsyncEnumerable<VideoFrame> ReadFramesAsync(
            string videoPath,
            FrameStreamRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            LastRequest = request;

            foreach (var (timestamp, image) in frames)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (timestamp < request.StartSeconds || timestamp > (request.EndSeconds ?? double.MaxValue))
                    continue;

                yield return new VideoFrame(timestamp, request.Crop is { } crop ? image.Crop(crop) : image);
                await Task.Yield();
            }
        }
    }
}
