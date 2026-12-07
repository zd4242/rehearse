using System.Threading;
using Avalonia.Media.Imaging;
using Rehearse.Features.Shared.Modals.TablatureExtraction;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests.TablatureExtraction;

public class TablatureExtractionModalViewModelTests
{
    [Fact]
    public async Task ScanAndNotationToggle_UpdatesCropBetweenTabOnlyAndFullSystem()
    {
        var video = new LocalVideoMedia
        {
            Title = "Tutorial",
            VideoId = Guid.NewGuid(),
            Items =
            [
                new LoopSection { Name = "Intro", StartTime = TimeSpan.FromSeconds(5), EndTime = TimeSpan.FromSeconds(25) }
            ]
        };
        var song = new Song { Title = "Song", Media = [video] };
        var resolver = new FakeSourceResolver();
        var pipeline = new FakeExtractionPipeline();

        using var vm = CreateVm(song, video, null, _ => Task.CompletedTask, resolver, pipeline);

        // Time range presets include Full video + the LoopSection.
        Assert.Equal(2, vm.TimeRangePresets.Count);
        Assert.Contains("Intro", vm.TimeRangePresets[1].DisplayName);

        await vm.ScanSelectedVideoAsync();

        Assert.True(vm.HasScannedVideo);
        Assert.True(vm.HasStandardNotationOption);
        Assert.False(vm.IncludeStandardNotation);

        // Defaults to TAB-only rect (Y = 400 / 1000 = 0.40)
        Assert.Equal(0.40, vm.NormalizedCropRect.Y, precision: 2);

        vm.IncludeStandardNotation = true;
        // Expands to FullSystemRect (Y = 200 / 1000 = 0.20)
        Assert.Equal(0.20, vm.NormalizedCropRect.Y, precision: 2);
    }

    [Fact]
    public async Task RunExtraction_ReviewAndSave_PassesSelectedLinesAndDisposesTempSource()
    {
        var video = new LocalVideoMedia { Title = "Tutorial", VideoId = Guid.NewGuid() };
        var existingTab = new TablatureMedia { Title = "Existing Tabs" };
        var song = new Song { Title = "Song", Media = [video, existingTab] };
        var resolver = new FakeSourceResolver();
        var pipeline = new FakeExtractionPipeline();

        TablatureExtractionSaveResult? saved = null;
        using var vm = CreateVm(song, video, existingTab, r =>
        {
            saved = r;
            return Task.CompletedTask;
        }, resolver, pipeline);

        Assert.Equal(existingTab, vm.SelectedDestination?.ExistingMedia);

        await vm.ScanSelectedVideoAsync();
        await vm.RunExtractionAsync();

        Assert.Equal(ExtractionModalStep.Review, vm.CurrentStep);
        Assert.Equal(3, vm.ExtractedLines.Count);
        // Line 0 (Unique) & Line 1 (MusicalRepeat) checked; Line 2 (DuplicateRepeatedBlock) unchecked by default.
        Assert.Equal(2, vm.IncludedLineCount);

        vm.HideAllDuplicates = true;
        Assert.Equal(1, vm.IncludedLineCount);

        vm.HideAllDuplicates = false;
        Assert.Equal(2, vm.IncludedLineCount);

        await vm.RefreshStitchedPreviewAsync();
        await vm.SavePagesAsync();

        Assert.NotNull(saved);
        Assert.Equal(existingTab, saved!.TargetMedia);
        Assert.Equal(video.Id, saved.SourceVideoMediaId);
        Assert.Single(saved.Pages);
        Assert.True(resolver.TempDisposed);
    }

    [Fact]
    public async Task LineInspectorAndPreviewZoom_NavigateAndClampCleanly()
    {
        var video = new LocalVideoMedia { Title = "Tutorial", VideoId = Guid.NewGuid() };
        var song = new Song { Title = "Song", Media = [video] };

        using var vm = CreateVm(song, video, null, _ => Task.CompletedTask, new FakeSourceResolver(), new FakeExtractionPipeline());
        await vm.ScanSelectedVideoAsync();
        await vm.RunExtractionAsync();

        // Preview zoom defaults to 100% (fit-to-viewport), zooms in up to 400%, resets back to 100%.
        Assert.Equal(1.0, vm.PreviewZoom);
        Assert.Equal("100%", vm.PreviewZoomText);
        Assert.False(vm.PreviewZoomOutCommand.CanExecute(null));

        vm.PreviewZoomInCommand.Execute(null);
        Assert.Equal(1.25, vm.PreviewZoom);
        Assert.Equal("125%", vm.PreviewZoomText);

        vm.PreviewResetZoomCommand.Execute(null);
        Assert.Equal(1.0, vm.PreviewZoom);

        // Single-line inspector opens on click, steps next/prev, and closes cleanly.
        Assert.False(vm.IsInspectingLine);
        vm.InspectLineCommand.Execute(vm.ExtractedLines[0]);
        Assert.True(vm.IsInspectingLine);
        Assert.Equal(vm.ExtractedLines[0], vm.InspectedLine);
        Assert.False(vm.CanInspectPreviousLine);
        Assert.True(vm.CanInspectNextLine);

        vm.InspectNextLineCommand.Execute(null);
        Assert.Equal(vm.ExtractedLines[1], vm.InspectedLine);
        Assert.True(vm.CanInspectPreviousLine);

        vm.CloseLineInspectorCommand.Execute(null);
        Assert.False(vm.IsInspectingLine);
        Assert.Null(vm.InspectedLine);
    }

    private static TablatureExtractionModalViewModel CreateVm(
        Song song,
        VideoMediaBase? initialVideo,
        TablatureMedia? initialDest,
        Func<TablatureExtractionSaveResult, Task> onSave,
        ITablatureVideoSourceResolver resolver,
        ITablatureExtractionPipeline pipeline)
    {
        return new TablatureExtractionModalViewModel(
            song,
            initialVideo,
            initialDest,
            onSave,
            resolver,
            pipeline,
            new NullBitmapFactory(),
            new FakeModalService(),
            new FakeLoggingService(),
            new FakeNotificationService(),
            autoStartScan: false);
    }

    private sealed class NullBitmapFactory : ITablatureBitmapFactory
    {
        public Bitmap? FromBgr(BgrImage image) => null;
        public Bitmap? FromPng(byte[] pngBytes) => null;
    }

    private sealed class FakeSourceResolver : ITablatureVideoSourceResolver
    {
        public bool TempDisposed { get; private set; }

        public Task<ResolvedVideoSource> ResolveAsync(
            Song song,
            VideoMediaBase media,
            IProgress<double>? downloadProgress = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ResolvedVideoSource("fake.mp4", isTemporary: true, () => TempDisposed = true));
        }
    }

    private sealed class FakeExtractionPipeline : ITablatureExtractionPipeline
    {
        private readonly BgrImage _img = new(10, 4, new byte[10 * 4 * 3]);

        public Task<TablatureScanResult> ScanAsync(
            string videoPath,
            TablatureScanOptions? options = null,
            IProgress<TablatureExtractionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var proposal = new TablatureRegionProposal(
                Found: true,
                LayoutMode: TablatureLayoutMode.SingleLine,
                TabOnlyRect: new ImageRect(100, 400, 800, 200),
                FullSystemRect: new ImageRect(100, 200, 800, 400),
                SecondaryTabRect: null,
                SecondaryFullSystemRect: null,
                BestPreviewTimestampSeconds: 12.0,
                BestPreviewFrameIndex: 2,
                Confidence: 0.92);

            return Task.FromResult(new TablatureScanResult(new VideoStreamProbe(1000, 1000, 120), proposal));
        }

        public Task<BgrImage?> ReadPreviewFrameAsync(
            string videoPath,
            double timestampSeconds,
            int maxWidth,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<BgrImage?>(_img);

        public Task<IReadOnlyList<DeduplicatedTabLine>> ExtractAsync(
            string videoPath,
            TablatureExtractionRequest request,
            IProgress<TablatureExtractionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<DeduplicatedTabLine> lines =
            [
                new(new CleanedTabLine(0, 0, 0, 10, _img, _img, false, new RgbColor(255, 255, 255), []), 0, null, 1.0, DuplicateClassification.Unique, true),
                new(new CleanedTabLine(1, 0, 20, 30, _img, _img, false, new RgbColor(255, 255, 255), []), 0, 0, 0.95, DuplicateClassification.MusicalRepeat, true),
                new(new CleanedTabLine(2, 0, 60, 75, _img, _img, false, new RgbColor(255, 255, 255), []), 0, 0, 0.96, DuplicateClassification.DuplicateRepeatedBlock, false)
            ];
            return Task.FromResult(lines);
        }

        public Task<IReadOnlyList<StitchedTablaturePage>> StitchPagesAsync(
            IReadOnlyList<DeduplicatedTabLine> lines,
            IReadOnlySet<int> includedLineIndices,
            PageStitchOptions? options = null,
            IProgress<TablatureExtractionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var syncInfos = lines
                .Where(l => includedLineIndices.Contains(l.Line.Index))
                .Select(l => new TablatureLineSyncInfo(l.Line.StartSeconds, l.Line.EndSeconds, 0.1, 0.5))
                .ToList();

            IReadOnlyList<StitchedTablaturePage> pages = [new([1, 2, 3], 100, 200, syncInfos)];
            return Task.FromResult(pages);
        }
    }
}
