using System.Collections.ObjectModel;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Threading;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.MediaControls.Timeline;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services.Contracts;
using Rehearse.Services.TablatureExtraction.Contracts;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Features.Shared.Modals.TablatureExtraction;

public delegate TablatureExtractionModalViewModel TablatureExtractionModalFactory(
    Song song,
    VideoMediaBase? initialVideo,
    TablatureMedia? initialDestination,
    Func<TablatureExtractionSaveResult, Task> onSaveAsync);

public sealed class TablatureExtractionModalViewModel : ViewModelBase
{
    private const int _previewFrameMaxWidth = 960;
    private static readonly NormalizedRect _fallbackCropRect = new(0.05, 0.65, 0.90, 0.28);

    private readonly Song _song;
    private readonly Func<TablatureExtractionSaveResult, Task> _onSaveAsync;
    private readonly ITablatureVideoSourceResolver _sourceResolver;
    private readonly ITablatureExtractionPipeline _pipeline;
    private readonly ITablatureBitmapFactory _bitmapFactory;
    private readonly IModalService _modalService;
    private readonly ILoggingService _loggingService;
    private readonly INotificationService _notificationService;

    private ResolvedVideoSource? _resolvedSource;
    private CancellationTokenSource? _operationCts;
    private CancellationTokenSource? _previewStitchCts;
    private TablatureScanResult? _lastScanResult;
    private IReadOnlyList<StitchedTablaturePage> _stitchedPreviewPages = [];
    private bool _suppressTimePresetSync;
    private bool _isDisposed;

    public ObservableCollection<VideoMediaBase> AvailableVideos { get; } = [];
    public ObservableCollection<ExtractionDestinationOption> AvailableDestinations { get; } = [];
    public ObservableCollection<ExtractionTimeRangePreset> TimeRangePresets { get; } = [];
    public ObservableCollection<ExtractedLineItemViewModel> ExtractedLines { get; } = [];
    public IReadOnlyList<TablatureColorMode> ColorModes { get; } =
        [TablatureColorMode.Original, TablatureColorMode.Light, TablatureColorMode.Dark];

    [Reactive] public ExtractionModalStep CurrentStep { get; private set; } = ExtractionModalStep.Setup;
    [ObservableAsProperty] public bool IsSetupStep { get; }
    [ObservableAsProperty] public bool IsExtractingStep { get; }
    [ObservableAsProperty] public bool IsReviewStep { get; }

    // Step 1: Setup state
    [Reactive] public VideoMediaBase? SelectedVideo { get; set; }
    [Reactive] public ExtractionDestinationOption? SelectedDestination { get; set; }
    [Reactive] public string NewTabTitle { get; set; } = "Extracted Tabs";
    [ObservableAsProperty] public bool IsCreatingNewTab { get; }

    [Reactive] public ExtractionTimeRangePreset? SelectedTimeRangePreset { get; set; }
    [Reactive] public string StartTimeText { get; set; } = "0:00";
    [Reactive] public string EndTimeText { get; set; } = string.Empty;

    [Reactive] public bool IncludeStandardNotation { get; set; }
    [Reactive] public bool HasStandardNotationOption { get; private set; }
    [Reactive] public NormalizedRect NormalizedCropRect { get; set; } = _fallbackCropRect;
    [Reactive] public NormalizedRect? NormalizedSecondaryCropRect { get; set; }

    [Reactive] public Bitmap? PreviewFrameBitmap { get; private set; }
    [Reactive] public double PreviewTimestampSeconds { get; private set; }
    [Reactive] public double VideoDurationSeconds { get; private set; }
    [ObservableAsProperty] public string PreviewTimestampText { get; } = "0:00";

    [Reactive] public bool IsScanning { get; private set; }
    [Reactive] public bool HasScannedVideo { get; private set; }
    [Reactive] public string ScanStatusText { get; private set; } = string.Empty;
    [Reactive] public string LayoutSummaryText { get; private set; } = string.Empty;
    [Reactive] public string? ErrorMessage { get; private set; }

    // Step 2: Extracting state
    [Reactive] public double ExtractionProgress { get; private set; }
    [Reactive] public string ExtractionStatusText { get; private set; } = string.Empty;

    // Step 3: Review & Stitch state
    [Reactive] public int LinesPerPage { get; set; } = 5;
    [Reactive] public bool HideAllDuplicates { get; set; }
    [Reactive] public bool Sharpen { get; set; } = true;
    [Reactive] public TablatureColorMode ColorMode { get; set; } = TablatureColorMode.Original;
    [Reactive] public bool IsSaving { get; private set; }
    [Reactive] public int PreviewPageIndex { get; set; }
    [Reactive] public int PreviewPageCount { get; private set; }
    [Reactive] public Bitmap? CurrentPreviewPageBitmap { get; private set; }
    [Reactive] public double PreviewZoom { get; set; } = 1.0;
    [ObservableAsProperty] public string PreviewZoomText { get; } = "100%";
    [ObservableAsProperty] public string PreviewPageCounterText { get; } = string.Empty;
    [ObservableAsProperty] public bool CanGoToPreviousPreviewPage { get; }
    [ObservableAsProperty] public bool CanGoToNextPreviewPage { get; }
    [Reactive] public int IncludedLineCount { get; private set; }
    [Reactive] public ExtractedLineItemViewModel? InspectedLine { get; private set; }
    [Reactive] public ExtractedLineItemViewModel? HoveredLine { get; set; }
    [ObservableAsProperty] public bool IsInspectingLine { get; }
    [ObservableAsProperty] public bool IsHoverPreviewVisible { get; }
    [ObservableAsProperty] public bool CanInspectPreviousLine { get; }
    [ObservableAsProperty] public bool CanInspectNextLine { get; }

    // Commands
    public ICommand CancelCommand { get; }
    public ICommand RescanCommand { get; }
    public ICommand JumpPreviewBackCommand { get; }
    public ICommand JumpPreviewForwardCommand { get; }
    public ICommand StartExtractionCommand { get; }
    public ICommand BackToSetupCommand { get; }
    public ICommand PreviousPreviewPageCommand { get; }
    public ICommand NextPreviewPageCommand { get; }
    public ICommand PreviewZoomInCommand { get; }
    public ICommand PreviewZoomOutCommand { get; }
    public ICommand PreviewResetZoomCommand { get; }
    public ICommand InspectLineCommand { get; }
    public ICommand CloseLineInspectorCommand { get; }
    public ICommand InspectPreviousLineCommand { get; }
    public ICommand InspectNextLineCommand { get; }
    public ICommand MoveLineUpCommand { get; }
    public ICommand MoveLineDownCommand { get; }
    public ICommand SavePagesCommand { get; }

    public TablatureExtractionModalViewModel(
        Song song,
        VideoMediaBase? initialVideo,
        TablatureMedia? initialDestination,
        Func<TablatureExtractionSaveResult, Task> onSaveAsync,
        ITablatureVideoSourceResolver sourceResolver,
        ITablatureExtractionPipeline pipeline,
        ITablatureBitmapFactory bitmapFactory,
        IModalService modalService,
        ILoggingService loggingService,
        INotificationService notificationService,
        bool autoStartScan = true)
    {
        _song = song;
        _onSaveAsync = onSaveAsync;
        _sourceResolver = sourceResolver;
        _pipeline = pipeline;
        _bitmapFactory = bitmapFactory;
        _modalService = modalService;
        _loggingService = loggingService;
        _notificationService = notificationService;

        this.WhenAnyValue(x => x.CurrentStep)
            .Select(s => s == ExtractionModalStep.Setup)
            .ToPropertyEx(this, x => x.IsSetupStep)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentStep)
            .Select(s => s == ExtractionModalStep.Extracting)
            .ToPropertyEx(this, x => x.IsExtractingStep)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.CurrentStep)
            .Select(s => s == ExtractionModalStep.Review)
            .ToPropertyEx(this, x => x.IsReviewStep)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedDestination)
            .Select(d => d?.IsNewTab != false)
            .ToPropertyEx(this, x => x.IsCreatingNewTab)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.PreviewTimestampSeconds)
            .Select(t => TimecodeParser.FormatCompact(TimeSpan.FromSeconds(Math.Max(0, t))))
            .ToPropertyEx(this, x => x.PreviewTimestampText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.PreviewPageIndex, x => x.PreviewPageCount,
                (idx, count) => count > 0 ? $"Page {idx + 1} / {count}" : "No pages selected")
            .ToPropertyEx(this, x => x.PreviewPageCounterText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.PreviewPageIndex)
            .Select(idx => idx > 0)
            .ToPropertyEx(this, x => x.CanGoToPreviousPreviewPage)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.PreviewPageIndex, x => x.PreviewPageCount, (idx, count) => idx < count - 1)
            .ToPropertyEx(this, x => x.CanGoToNextPreviewPage)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.PreviewZoom)
            .Select(z => $"{Math.Round(z * 100):0}%")
            .ToPropertyEx(this, x => x.PreviewZoomText)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.InspectedLine)
            .Select(line => line != null)
            .ToPropertyEx(this, x => x.IsInspectingLine)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.HoveredLine, x => x.InspectedLine, (hovered, inspected) => hovered != null && inspected == null)
            .ToPropertyEx(this, x => x.IsHoverPreviewVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.InspectedLine)
            .Select(line => line != null && ExtractedLines.IndexOf(line) > 0)
            .ToPropertyEx(this, x => x.CanInspectPreviousLine)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.InspectedLine)
            .Select(line => line != null && ExtractedLines.IndexOf(line) is >= 0 and var idx && idx < ExtractedLines.Count - 1)
            .ToPropertyEx(this, x => x.CanInspectNextLine)
            .DisposeWith(Disposables);

        PopulateVideoAndDestinationOptions(initialVideo, initialDestination);

        CancelCommand = ReactiveCommand.Create(CancelAndClose);

        var canScan = this.WhenAnyValue(x => x.SelectedVideo, x => x.IsScanning, (v, scanning) => v != null && !scanning);
        RescanCommand = ReactiveCommand.CreateFromTask(ScanSelectedVideoAsync, canScan);

        var canScrub = this.WhenAnyValue(x => x.HasScannedVideo, x => x.IsScanning, (has, scanning) => has && !scanning);
        JumpPreviewBackCommand = ReactiveCommand.CreateFromTask(() => StepPreviewFrameAsync(-10), canScrub);
        JumpPreviewForwardCommand = ReactiveCommand.CreateFromTask(() => StepPreviewFrameAsync(10), canScrub);

        var canExtract = this.WhenAnyValue(
            x => x.HasScannedVideo,
            x => x.IsScanning,
            x => x.NormalizedCropRect,
            (has, scanning, rect) => has && !scanning && rect.Width > 0.05 && rect.Height > 0.02);
        StartExtractionCommand = ReactiveCommand.CreateFromTask(RunExtractionAsync, canExtract);

        BackToSetupCommand = ReactiveCommand.Create(() =>
        {
            InspectedLine = null;
            HoveredLine = null;
            ErrorMessage = null;
            CurrentStep = ExtractionModalStep.Setup;
        });

        PreviousPreviewPageCommand = ReactiveCommand.Create(
            () => SetPreviewPageIndex(PreviewPageIndex - 1),
            this.WhenAnyValue(x => x.CanGoToPreviousPreviewPage));

        NextPreviewPageCommand = ReactiveCommand.Create(
            () => SetPreviewPageIndex(PreviewPageIndex + 1),
            this.WhenAnyValue(x => x.CanGoToNextPreviewPage));

        PreviewZoomInCommand = ReactiveCommand.Create(
            () => { PreviewZoom = Math.Min(4.0, Math.Round(PreviewZoom + 0.25, 2)); },
            this.WhenAnyValue(x => x.PreviewZoom, z => z < 4.0));

        PreviewZoomOutCommand = ReactiveCommand.Create(
            () => { PreviewZoom = Math.Max(1.0, Math.Round(PreviewZoom - 0.25, 2)); },
            this.WhenAnyValue(x => x.PreviewZoom, z => z > 1.0));

        PreviewResetZoomCommand = ReactiveCommand.Create(
            () => { PreviewZoom = 1.0; },
            this.WhenAnyValue(x => x.PreviewZoom, z => Math.Abs(z - 1.0) > 0.01));

        InspectLineCommand = ReactiveCommand.Create<ExtractedLineItemViewModel>(InspectLine);

        CloseLineInspectorCommand = ReactiveCommand.Create(() =>
        {
            InspectedLine = null;
        });

        InspectPreviousLineCommand = ReactiveCommand.Create(
            () => StepInspectedLine(-1),
            this.WhenAnyValue(x => x.CanInspectPreviousLine));

        InspectNextLineCommand = ReactiveCommand.Create(
            () => StepInspectedLine(1),
            this.WhenAnyValue(x => x.CanInspectNextLine));

        MoveLineUpCommand = ReactiveCommand.Create<ExtractedLineItemViewModel>(MoveLineUp);
        MoveLineDownCommand = ReactiveCommand.Create<ExtractedLineItemViewModel>(MoveLineDown);

        var canSave = this.WhenAnyValue(
            x => x.IncludedLineCount,
            x => x.IsSaving,
            (count, saving) => count > 0 && !saving);
        SavePagesCommand = ReactiveCommand.CreateFromTask(SavePagesAsync, canSave);

        this.WhenAnyValue(x => x.SelectedTimeRangePreset)
            .Skip(1)
            .Where(p => p != null && !_suppressTimePresetSync)
            .Subscribe(preset => ApplyTimeRangePreset(preset!))
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IncludeStandardNotation)
            .Skip(1)
            .Subscribe(_ => ApplyDetectedCropFromLastScan())
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.HideAllDuplicates)
            .Skip(1)
            .Subscribe(ApplyHideAllDuplicatesToggle)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.LinesPerPage, x => x.Sharpen, x => x.ColorMode)
            .Skip(1)
            .Where(_ => CurrentStep == ExtractionModalStep.Review)
            .Subscribe(changed =>
            {
                FireAndForget(RefreshStitchedPreviewAsync());
            })
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SelectedVideo)
            .Skip(1)
            .Where(v => v != null)
            .Subscribe(video =>
            {
                RebuildTimeRangePresets();
                FireAndForget(ScanSelectedVideoAsync());
            })
            .DisposeWith(Disposables);

        if (autoStartScan && SelectedVideo != null)
            RxApp.MainThreadScheduler.Schedule(() => _ = ScanSelectedVideoAsync());
    }

    private void PopulateVideoAndDestinationOptions(VideoMediaBase? initialVideo, TablatureMedia? initialDestination)
    {
        foreach (var video in _song.Media.OfType<VideoMediaBase>())
            AvailableVideos.Add(video);

        SelectedVideo = initialVideo != null && AvailableVideos.Contains(initialVideo)
            ? initialVideo
            : AvailableVideos.FirstOrDefault();

        var newTabOption = new ExtractionDestinationOption(null, "Create new Tablature tab");
        AvailableDestinations.Add(newTabOption);

        foreach (var tab in _song.Media.OfType<TablatureMedia>())
            AvailableDestinations.Add(new ExtractionDestinationOption(tab, $"Append to \"{tab.Title}\""));

        SelectedDestination = initialDestination != null
            ? AvailableDestinations.FirstOrDefault(d => d.ExistingMedia == initialDestination) ?? newTabOption
            : newTabOption;

        RebuildTimeRangePresets();
    }

    private void RebuildTimeRangePresets()
    {
        _suppressTimePresetSync = true;
        try
        {
            TimeRangePresets.Clear();
            var fullVideo = new ExtractionTimeRangePreset("Full video", 0, null);
            TimeRangePresets.Add(fullVideo);

            if (SelectedVideo != null)
            {
                foreach (var item in SelectedVideo.Items)
                {
                    if (item is LoopSection { StartTime: { } sectionStart, EndTime: { } sectionEnd } section)
                    {
                        var label = $"{section.Name} ({TimecodeParser.FormatCompact(sectionStart)} – {TimecodeParser.FormatCompact(sectionEnd)})";
                        TimeRangePresets.Add(new ExtractionTimeRangePreset(label, sectionStart.TotalSeconds, sectionEnd.TotalSeconds));
                    }
                    else if (item is LoopSectionGroup group)
                    {
                        var bounded = group.Sections
                            .Where(s => s.StartTime.HasValue && s.EndTime.HasValue)
                            .ToList();

                        if (bounded.Count > 0)
                        {
                            var start = bounded.Min(s => s.StartTime!.Value);
                            var end = bounded.Max(s => s.EndTime!.Value);
                            var label = $"{group.Name} ({TimecodeParser.FormatCompact(start)} – {TimecodeParser.FormatCompact(end)})";
                            TimeRangePresets.Add(new ExtractionTimeRangePreset(label, start.TotalSeconds, end.TotalSeconds));
                        }
                    }
                }
            }

            SelectedTimeRangePreset = fullVideo;
            StartTimeText = "0:00";
            EndTimeText = VideoDurationSeconds > 0
                ? TimecodeParser.FormatCompact(TimeSpan.FromSeconds(VideoDurationSeconds))
                : string.Empty;
        }
        finally
        {
            _suppressTimePresetSync = false;
        }
    }

    private void ApplyTimeRangePreset(ExtractionTimeRangePreset preset)
    {
        StartTimeText = TimecodeParser.FormatCompact(TimeSpan.FromSeconds(preset.StartSeconds));
        var end = preset.EndSeconds ?? (VideoDurationSeconds > 0 ? VideoDurationSeconds : (double?)null);
        EndTimeText = end is > 0
            ? TimecodeParser.FormatCompact(TimeSpan.FromSeconds(end.Value))
            : string.Empty;
    }

    public async Task ScanSelectedVideoAsync()
    {
        if (SelectedVideo == null || _isDisposed)
            return;

        ResetOperationCancellation();
        var ct = _operationCts!.Token;

        IsScanning = true;
        HasScannedVideo = false;
        ErrorMessage = null;
        LayoutSummaryText = string.Empty;
        ScanStatusText = SelectedVideo is YouTubeVideoMedia
            ? "Preparing video stream..."
            : "Inspecting video...";

        try
        {
            await DisposeResolvedSourceAsync();

            var downloadProgress = new Progress<double>(p =>
                ScanStatusText = $"Downloading temporary video stream... {p * 100:F0}%");

            _resolvedSource = await _sourceResolver.ResolveAsync(_song, SelectedVideo, downloadProgress, ct);
            ct.ThrowIfCancellationRequested();

            ScanStatusText = "Scanning for tablature regions...";
            var scanProgress = new Progress<TablatureExtractionProgress>(p =>
                ScanStatusText = $"Scanning frames... {p.Fraction * 100:F0}%");

            var (startSec, endSec) = ParseTimeRange(fallbackDuration: null);
            var scanOptions = new TablatureScanOptions(StartSeconds: startSec, EndSeconds: endSec);
            _lastScanResult = await _pipeline.ScanAsync(_resolvedSource.Path, scanOptions, scanProgress, ct);

            VideoDurationSeconds = _lastScanResult.Video.DurationSeconds;
            if (string.IsNullOrWhiteSpace(EndTimeText) && VideoDurationSeconds > 0)
                EndTimeText = TimecodeParser.FormatCompact(TimeSpan.FromSeconds(VideoDurationSeconds));

            HasStandardNotationOption = _lastScanResult.Proposal.FullSystemRect != null;
            if (!HasStandardNotationOption)
                IncludeStandardNotation = false;

            ApplyDetectedCropFromLastScan();

            var previewTimestamp = _lastScanResult.Proposal.Found
                ? _lastScanResult.Proposal.BestPreviewTimestampSeconds
                : Math.Min(startSec + 5.0, Math.Max(0, VideoDurationSeconds * 0.25));

            await LoadPreviewFrameAsync(previewTimestamp, ct);

            LayoutSummaryText = _lastScanResult.Proposal.Found
                ? _lastScanResult.Proposal.LayoutMode == TablatureLayoutMode.DualAlternating
                    ? "Detected 2-line alternating tablature layout"
                    : "Detected tablature staff region"
                : "No tablature auto-detected — drag the crop box to select the tab region manually";

            HasScannedVideo = true;
        }
        catch (OperationCanceledException)
        {
            // Cancelled by user or video switch.
        }
        catch (Exception ex)
        {
            _loggingService.Error("Tablature scan failed", ex);
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsScanning = false;
            ScanStatusText = string.Empty;
        }
    }

    private void ApplyDetectedCropFromLastScan()
    {
        if (_lastScanResult == null)
            return;

        var video = _lastScanResult.Video;
        var proposal = _lastScanResult.Proposal;

        if (!proposal.Found)
        {
            NormalizedCropRect = _fallbackCropRect;
            NormalizedSecondaryCropRect = null;
            return;
        }

        var primaryRect = IncludeStandardNotation && proposal.FullSystemRect is { } full
            ? full
            : proposal.TabOnlyRect;

        NormalizedCropRect = primaryRect.ToNormalized(video.Width, video.Height);

        var secondaryRect = IncludeStandardNotation && proposal.SecondaryFullSystemRect is { } secFull
            ? secFull
            : proposal.SecondaryTabRect;

        NormalizedSecondaryCropRect = secondaryRect?.ToNormalized(video.Width, video.Height);
    }

    private async Task StepPreviewFrameAsync(double deltaSeconds)
    {
        if (_resolvedSource == null || _lastScanResult == null)
            return;

        var target = Math.Clamp(PreviewTimestampSeconds + deltaSeconds, 0, Math.Max(0, VideoDurationSeconds - 0.1));
        ResetOperationCancellation();

        try
        {
            await LoadPreviewFrameAsync(target, _operationCts!.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to load preview frame at {target:F1}s: {ex.Message}");
        }
    }

    private async Task LoadPreviewFrameAsync(double timestampSeconds, CancellationToken ct)
    {
        if (_resolvedSource == null)
            return;

        var image = await _pipeline.ReadPreviewFrameAsync(_resolvedSource.Path, timestampSeconds, _previewFrameMaxWidth, ct);
        if (image == null || _isDisposed)
            return;

        var nextBitmap = _bitmapFactory.FromBgr(image);
        var oldBitmap = PreviewFrameBitmap;
        PreviewFrameBitmap = nextBitmap;
        PreviewTimestampSeconds = timestampSeconds;
        oldBitmap?.Dispose();
    }

    public async Task RunExtractionAsync()
    {
        if (_resolvedSource == null || _lastScanResult == null || _isDisposed)
            return;

        ResetOperationCancellation();
        var ct = _operationCts!.Token;

        ErrorMessage = null;
        CurrentStep = ExtractionModalStep.Extracting;
        ExtractionProgress = 0;
        ExtractionStatusText = "Extracting tablature lines...";

        try
        {
            var video = _lastScanResult.Video;
            var primaryPixels = NormalizedCropRect.ToImageRect(video.Width, video.Height);
            ImageRect? secondaryPixels = NormalizedSecondaryCropRect is { } sec
                ? sec.ToImageRect(video.Width, video.Height)
                : null;

            var (startSec, endSec) = ParseTimeRange(video.DurationSeconds);
            var request = new TablatureExtractionRequest(
                PrimaryRect: primaryPixels,
                SecondaryRect: secondaryPixels,
                StartSeconds: startSec,
                EndSeconds: endSec);

            var progress = new Progress<TablatureExtractionProgress>(p =>
            {
                ExtractionProgress = p.Stage switch
                {
                    TablatureExtractionStage.Extracting => p.Fraction * 85.0,
                    TablatureExtractionStage.Cleaning => 88.0,
                    TablatureExtractionStage.Deduplicating => 90.0 + p.Fraction * 10.0,
                    _ => ExtractionProgress
                };

                ExtractionStatusText = p.Stage switch
                {
                    TablatureExtractionStage.Extracting => $"Scanning video frames... {p.Fraction * 100:F0}%",
                    TablatureExtractionStage.Cleaning => "Removing moving playheads...",
                    TablatureExtractionStage.Deduplicating => "Detecting repeated sections...",
                    _ => ExtractionStatusText
                };
            });

            var extracted = await _pipeline.ExtractAsync(_resolvedSource.Path, request, progress, ct);
            ct.ThrowIfCancellationRequested();

            if (extracted.Count == 0)
            {
                CurrentStep = ExtractionModalStep.Setup;
                ErrorMessage = "No tablature lines were found in the selected region and time range. Try adjusting the crop box.";
                return;
            }

            PopulateReviewLines(extracted);
            CurrentStep = ExtractionModalStep.Review;
            await RefreshStitchedPreviewAsync();
        }
        catch (OperationCanceledException)
        {
            if (!_isDisposed)
                CurrentStep = ExtractionModalStep.Setup;
        }
        catch (Exception ex)
        {
            _loggingService.Error("Tablature extraction failed", ex);
            CurrentStep = ExtractionModalStep.Setup;
            ErrorMessage = ex.Message;
        }
    }

    private void PopulateReviewLines(IReadOnlyList<DeduplicatedTabLine> extracted)
    {
        DisposeExtractedLines();

        foreach (var line in extracted)
        {
            var itemVm = new ExtractedLineItemViewModel(line, _bitmapFactory);
            itemVm.WhenAnyValue(x => x.IsIncluded, x => x.UseRawFrame, x => x.PageBreakBefore)
                .Skip(1)
                .Subscribe(_ =>
                {
                    UpdateIncludedLineCount();
                    FireAndForget(RefreshStitchedPreviewAsync());
                })
                .DisposeWith(Disposables);

            ExtractedLines.Add(itemVm);
        }

        HideAllDuplicates = false;
        UpdateIncludedLineCount();
    }

    private void ApplyHideAllDuplicatesToggle(bool hideAll)
    {
        foreach (var item in ExtractedLines)
        {
            if (item.IsMusicalRepeat)
                item.IsIncluded = !hideAll;
        }

        UpdateIncludedLineCount();
        _ = RefreshStitchedPreviewAsync();
    }

    private void MoveLineUp(ExtractedLineItemViewModel? item)
    {
        if (item == null)
            return;

        var idx = ExtractedLines.IndexOf(item);
        if (idx <= 0)
            return;

        ExtractedLines.Move(idx, idx - 1);
        _ = RefreshStitchedPreviewAsync();
    }

    private void MoveLineDown(ExtractedLineItemViewModel? item)
    {
        if (item == null)
            return;

        var idx = ExtractedLines.IndexOf(item);
        if (idx < 0 || idx >= ExtractedLines.Count - 1)
            return;

        ExtractedLines.Move(idx, idx + 1);
        _ = RefreshStitchedPreviewAsync();
    }

    private void UpdateIncludedLineCount()
    {
        IncludedLineCount = ExtractedLines.Count(l => l.IsIncluded);
    }

    private void InspectLine(ExtractedLineItemViewModel? item)
    {
        if (item == null)
            return;

        HoveredLine = null;
        InspectedLine = item;
        JumpPreviewToPageContainingLine(item);
    }

    private void StepInspectedLine(int delta)
    {
        if (InspectedLine == null)
            return;

        var idx = ExtractedLines.IndexOf(InspectedLine);
        var nextIdx = idx + delta;
        if (idx < 0 || nextIdx < 0 || nextIdx >= ExtractedLines.Count)
            return;

        InspectLine(ExtractedLines[nextIdx]);
    }

    private void JumpPreviewToPageContainingLine(ExtractedLineItemViewModel item)
    {
        if (!item.IsIncluded || _stitchedPreviewPages.Count == 0)
            return;

        var start = item.Source.Line.StartSeconds;
        var end = item.Source.Line.EndSeconds;

        for (var p = 0; p < _stitchedPreviewPages.Count; p++)
        {
            if (_stitchedPreviewPages[p].LineSyncInfos.Any(s =>
                    Math.Abs(s.StartSeconds - start) < 0.01 && Math.Abs(s.EndSeconds - end) < 0.01))
            {
                SetPreviewPageIndex(p);
                return;
            }
        }
    }

    public async Task RefreshStitchedPreviewAsync()
    {
        if (_isDisposed || ExtractedLines.Count == 0)
            return;

        _previewStitchCts?.Cancel();
        _previewStitchCts?.Dispose();
        _previewStitchCts = new CancellationTokenSource();
        var ct = _previewStitchCts.Token;

        try
        {
            var orderedDeduplicated = ExtractedLines
                .Select(item => item.Source with { Line = item.EffectiveLine })
                .ToList();

            var includedIndices = ExtractedLines
                .Where(item => item.IsIncluded)
                .Select(item => item.Source.Line.Index)
                .ToHashSet();

            if (includedIndices.Count == 0)
            {
                _stitchedPreviewPages = [];
                PreviewPageCount = 0;
                PreviewPageIndex = 0;
                ReplacePreviewPageBitmap(null);
                return;
            }

            var manualBreaks = ExtractedLines
                .Where(item => item.IsIncluded && item.PageBreakBefore)
                .Select(item => item.Source.Line.Index)
                .ToHashSet();

            var options = new PageStitchOptions(
                LinesPerPage: LinesPerPage,
                ColorMode: ColorMode,
                Sharpen: Sharpen,
                ManualPageBreakBeforeIndices: manualBreaks);

            var pages = await _pipeline.StitchPagesAsync(orderedDeduplicated, includedIndices, options, cancellationToken: ct);
            if (ct.IsCancellationRequested || _isDisposed)
                return;

            _stitchedPreviewPages = pages;
            PreviewPageCount = pages.Count;
            SetPreviewPageIndex(Math.Clamp(PreviewPageIndex, 0, Math.Max(0, pages.Count - 1)));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to render stitched preview: {ex.Message}");
        }
    }

    private void SetPreviewPageIndex(int index)
    {
        if (_stitchedPreviewPages.Count == 0)
        {
            PreviewPageIndex = 0;
            ReplacePreviewPageBitmap(null);
            return;
        }

        PreviewPageIndex = Math.Clamp(index, 0, _stitchedPreviewPages.Count - 1);
        var nextBitmap = _bitmapFactory.FromPng(_stitchedPreviewPages[PreviewPageIndex].PngBytes);
        ReplacePreviewPageBitmap(nextBitmap);
    }

    private void ReplacePreviewPageBitmap(Bitmap? nextBitmap)
    {
        var old = CurrentPreviewPageBitmap;
        CurrentPreviewPageBitmap = nextBitmap;
        old?.Dispose();
    }

    public async Task SavePagesAsync()
    {
        if (IsSaving || _stitchedPreviewPages.Count == 0)
            return;

        IsSaving = true;
        ErrorMessage = null;

        try
        {
            var sourceUrl = SelectedVideo switch
            {
                YouTubeVideoMedia yt => yt.YouTubeUrl,
                LocalVideoMedia local => local.SourceYouTubeUrl,
                _ => null
            };

            var title = string.IsNullOrWhiteSpace(NewTabTitle) ? "Extracted Tabs" : NewTabTitle.Trim();
            var result = new TablatureExtractionSaveResult(
                TargetMedia: SelectedDestination?.ExistingMedia,
                NewTabTitle: title,
                Pages: _stitchedPreviewPages,
                SourceVideoMediaId: SelectedVideo?.Id,
                SourceYouTubeUrl: sourceUrl);

            await _onSaveAsync(result);
            CancelAndClose();
        }
        catch (Exception ex)
        {
            _loggingService.Error("Failed to save extracted tablature pages", ex);
            _notificationService.ShowError($"Failed to save tablature pages: {ex.Message}", ex);
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsSaving = false;
        }
    }

    private (double StartSeconds, double? EndSeconds) ParseTimeRange(double? fallbackDuration)
    {
        var start = TimecodeParser.TryParse(StartTimeText, out var parsedStart)
            ? Math.Max(0, parsedStart.TotalSeconds)
            : 0;

        double? end = TimecodeParser.TryParse(EndTimeText, out var parsedEnd) && parsedEnd.TotalSeconds > start
            ? parsedEnd.TotalSeconds
            : fallbackDuration;

        return (start, end);
    }

    private void CancelAndClose()
    {
        _operationCts?.Cancel();
        _previewStitchCts?.Cancel();
        _modalService.CloseModal();
        Dispose();
    }

    private void ResetOperationCancellation()
    {
        _operationCts?.Cancel();
        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
    }

    private async Task DisposeResolvedSourceAsync()
    {
        if (_resolvedSource == null)
            return;

        var source = _resolvedSource;
        _resolvedSource = null;
        await source.DisposeAsync();
    }

    private void DisposeExtractedLines()
    {
        InspectedLine = null;
        HoveredLine = null;
        foreach (var item in ExtractedLines)
            item.Dispose();

        ExtractedLines.Clear();
    }

    private static void FireAndForget(Task _)
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (_isDisposed)
            return;

        if (disposing)
        {
            _isDisposed = true;
            _operationCts?.Cancel();
            _operationCts?.Dispose();
            _previewStitchCts?.Cancel();
            _previewStitchCts?.Dispose();

            DisposeExtractedLines();

            var previewFrame = PreviewFrameBitmap;
            PreviewFrameBitmap = null;
            previewFrame?.Dispose();

            ReplacePreviewPageBitmap(null);

            var resolved = _resolvedSource;
            _resolvedSource = null;
            if (resolved != null)
                _ = resolved.DisposeAsync();
        }

        base.Dispose(disposing);
    }
}
