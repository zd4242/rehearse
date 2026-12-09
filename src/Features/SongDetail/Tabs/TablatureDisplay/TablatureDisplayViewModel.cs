using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Windows.Input;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using Rehearse.Core;
using Rehearse.Features.Shared.Contracts;
using Rehearse.Features.Shared.Modals.Confirmation;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Platform;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

public class TablatureDisplayViewModel : ViewModelBase
{
    public ObservableCollection<TablatureImage> Images { get; } = [];

    [Reactive] public int SelectedIndex { get; set; }
    [Reactive] public bool IsManagingImages { get; set; }
    [Reactive] public double Zoom { get; set; } = TablatureZoom.Min;
    [Reactive] public bool HasSourceVideos { get; set; }
    [Reactive] public bool HasSyncMetadata { get; private set; }
    [Reactive] public bool HasSyncedVideo { get; private set; }
    [Reactive] public string? SyncedVideoTitle { get; private set; }
    [Reactive] public bool IsFollowEnabled { get; set; }
    [Reactive] public bool IsFollowPausedByUser { get; private set; }
    [Reactive] public bool ShowActiveLineHighlight { get; set; } = true;
    [Reactive] public bool ShowPlayhead { get; set; } = true;
    [Reactive] public bool IsDockedInSplit { get; set; }
    [Reactive] public bool CanToggleSplitView { get; set; }
    [Reactive] public TablaturePlaybackOverlay? PlaybackOverlay { get; private set; }

    [ObservableAsProperty] public bool HasImages { get; }
    [ObservableAsProperty] public int TotalImageCount { get; }
    [ObservableAsProperty] public int CurrentPageNumber { get; }
    [ObservableAsProperty] public bool CanGoToNext { get; }
    [ObservableAsProperty] public bool CanGoToPrevious { get; }
    [ObservableAsProperty] public string? ZoomText { get; }
    [ObservableAsProperty] public bool IsSyncControlsVisible { get; }
    [ObservableAsProperty] public bool IsFollowActivelyTracking { get; }
    [ObservableAsProperty] public string? FollowButtonTooltip { get; }
    [ObservableAsProperty] public string? SplitViewTooltip { get; }

    // Commands
    public ICommand HandleImagePasteCommand { get; }
    public ICommand NextImageCommand { get; }
    public ICommand PreviousImageCommand { get; }
    public ICommand ToggleImageManagementCommand { get; }
    public ICommand MoveImageUpCommand { get; }
    public ICommand MoveImageDownCommand { get; }
    public ICommand DeleteCurrentImageCommand { get; }
    public ICommand RevealCurrentImageCommand { get; }
    public ICommand CopyCurrentImageCommand { get; }
    public ICommand OpenCurrentImageInEditorCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ResetZoomCommand { get; }
    public ICommand ExtractFromVideoCommand { get; }
    public ICommand ToggleFollowCommand { get; }
    public ICommand ResumeFollowCommand { get; }
    public ICommand ToggleLineHighlightCommand { get; }
    public ICommand TogglePlayheadCommand { get; }
    public ICommand ToggleSplitViewCommand { get; }

    private readonly Subject<Unit> _extractFromVideoRequested = new();
    public IObservable<Unit> ExtractFromVideoRequested => _extractFromVideoRequested.AsObservable();

    private readonly Subject<Unit> _toggleSplitRequested = new();
    public IObservable<Unit> ToggleSplitRequested => _toggleSplitRequested.AsObservable();

    private readonly Subject<double> _seekVideoRequested = new();
    public IObservable<double> SeekVideoRequested => _seekVideoRequested.AsObservable();

    private readonly Subject<TablatureFollowScrollRequest> _followScrollRequested = new();
    public IObservable<TablatureFollowScrollRequest> FollowScrollRequested => _followScrollRequested.AsObservable();

    private readonly SerialDisposable _syncedVideoSubs = new();
    private TablatureSyncTimeline _syncTimeline = TablatureSyncTimeline.Empty;
    private double _latestVideoSeconds;
    private bool _latestIsPlaying;
    private double _latestPlaybackRate = 1.0;
    private double? _lastProcessedVideoSeconds;
    private (int PageIndex, int LineIndex)? _lastScrolledLine;
    private const double _seekJumpThresholdSeconds = 1.5;

    // Services
    private readonly INotificationService _notificationService;
    private readonly ILoggingService _loggingService;
    private readonly IImageStorageService _imageStorageService;
    private readonly ISongDataService _songDataService;
    private readonly IModalService _modalService;
    private readonly ISongStateService _songStateService;
    private readonly ISettingsService _settingsService;

    private Song? _song;
    private TablatureMedia? _media;
    private TablatureMediaState? _pendingSavedState;
    private bool _isStateRestored;
    private bool _isDisposed;

    private bool ShouldPersistTablatureState =>
        _settingsService.Current is { RememberSongState: true, RememberTablatureState: true };

    public TablatureDisplayViewModel(
        INotificationService notificationService,
        ILoggingService loggingService,
        IHotkeyService hotkeyService,
        IImageStorageService imageStorageService,
        ISongDataService songDataService,
        IModalService modalService,
        ISongStateService songStateService,
        ISettingsService settingsService)
    {
        _notificationService = notificationService;
        _loggingService = loggingService;
        _imageStorageService = imageStorageService;
        _songDataService = songDataService;
        _modalService = modalService;
        _songStateService = songStateService;
        _settingsService = settingsService;

        var imageCount = Observable
            .FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                h => Images.CollectionChanged += h,
                h => Images.CollectionChanged -= h)
            .Select(_ => Images.Count)
            .StartWith(Images.Count);

        imageCount
            .Select(count => count > 0)
            .ToPropertyEx(this, x => x.HasImages);

        imageCount.ToPropertyEx(this, x => x.TotalImageCount);

        this.WhenAnyValue(x => x.SelectedIndex)
            .CombineLatest(imageCount, (index, count) => count > 0 ? index + 1 : 0)
            .ToPropertyEx(this, x => x.CurrentPageNumber);

        this.WhenAnyValue(x => x.SelectedIndex)
            .CombineLatest(imageCount, (index, count) => index < count - 1)
            .ToPropertyEx(this, x => x.CanGoToNext);

        this.WhenAnyValue(x => x.SelectedIndex)
            .Select(index => index > 0)
            .ToPropertyEx(this, x => x.CanGoToPrevious);

        NextImageCommand = ReactiveCommand.Create(
            () => ChangeImage(1),
            this.WhenAnyValue(x => x.CanGoToNext));

        PreviousImageCommand = ReactiveCommand.Create(
            () => ChangeImage(-1),
            this.WhenAnyValue(x => x.CanGoToPrevious));

        ToggleImageManagementCommand = ReactiveCommand.Create(() => { IsManagingImages = !IsManagingImages; });

        HandleImagePasteCommand = ReactiveCommand.CreateFromTask(AddImageFromClipboardAsync);

        MoveImageUpCommand = ReactiveCommand.CreateFromTask(
            () => MoveImageAsync(SelectedIndex, SelectedIndex - 1),
            this.WhenAnyValue(x => x.CanGoToPrevious));

        MoveImageDownCommand = ReactiveCommand.CreateFromTask(
            () => MoveImageAsync(SelectedIndex, SelectedIndex + 1),
            this.WhenAnyValue(x => x.CanGoToNext));

        var hasImages = this.WhenAnyValue(x => x.HasImages);

        DeleteCurrentImageCommand = ReactiveCommand.Create(ConfirmDeleteCurrentImage, hasImages);
        RevealCurrentImageCommand = ReactiveCommand.Create(RevealCurrentImage, hasImages);
        CopyCurrentImageCommand = ReactiveCommand.Create(CopyCurrentImageToClipboard, hasImages);
        OpenCurrentImageInEditorCommand = ReactiveCommand.Create(OpenCurrentImageInEditor, hasImages);

        var zoom = this.WhenAnyValue(x => x.Zoom);

        zoom.Select(level => $"{Math.Round(level * 100):0}%")
            .ToPropertyEx(this, x => x.ZoomText);

        ZoomInCommand = ReactiveCommand.Create(
            () => { Zoom = TablatureZoom.StepIn(Zoom); },
            zoom.CombineLatest(hasImages, (level, any) => any && TablatureZoom.CanStepIn(level)));

        ZoomOutCommand = ReactiveCommand.Create(
            () => { Zoom = TablatureZoom.StepOut(Zoom); },
            zoom.CombineLatest(hasImages, (level, any) => any && TablatureZoom.CanStepOut(level)));

        ResetZoomCommand = ReactiveCommand.Create(
            () => { Zoom = TablatureZoom.Min; },
            zoom.CombineLatest(hasImages, (level, any) => any && TablatureZoom.IsZoomed(level)));

        ExtractFromVideoCommand = ReactiveCommand.Create(
            () => _extractFromVideoRequested.OnNext(Unit.Default),
            this.WhenAnyValue(x => x.HasSourceVideos));

        _syncedVideoSubs.DisposeWith(Disposables);

        IsFollowEnabled = settingsService.Current.TablatureFollowVideoByDefault;
        ShowActiveLineHighlight = settingsService.Current.ShowTablatureLineHighlight;
        ShowPlayhead = settingsService.Current.ShowTablaturePlayhead;

        this.WhenAnyValue(x => x.HasSyncMetadata, x => x.HasSyncedVideo, x => x.IsManagingImages,
                (hasMeta, hasVideo, managing) => hasMeta && hasVideo && !managing)
            .ToPropertyEx(this, x => x.IsSyncControlsVisible)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsFollowEnabled, x => x.IsFollowPausedByUser, x => x.HasSyncMetadata, x => x.HasSyncedVideo,
                (follow, paused, hasMeta, hasVideo) => follow && !paused && hasMeta && hasVideo)
            .ToPropertyEx(this, x => x.IsFollowActivelyTracking)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.SyncedVideoTitle, x => x.IsFollowPausedByUser,
                (videoTitle, paused) =>
                {
                    if (paused)
                        return "Resume following video (F)";

                    return string.IsNullOrWhiteSpace(videoTitle)
                        ? "Follow video playback (F)"
                        : $"Follow \"{videoTitle}\" playback (F)";
                })
            .ToPropertyEx(this, x => x.FollowButtonTooltip)
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsDockedInSplit)
            .Select(docked => docked ? "Close split view (Ctrl+\\)" : "Show beside video (Ctrl+\\)")
            .ToPropertyEx(this, x => x.SplitViewTooltip)
            .DisposeWith(Disposables);

        var canSync = this.WhenAnyValue(x => x.HasSyncMetadata, x => x.HasSyncedVideo, (meta, video) => meta && video);

        ToggleFollowCommand = ReactiveCommand.Create(() =>
        {
            if (IsFollowEnabled && IsFollowPausedByUser)
            {
                ResumeFollow();
                return;
            }

            IsFollowEnabled = !IsFollowEnabled;
            IsFollowPausedByUser = false;
            _lastScrolledLine = null;
            UpdatePlaybackSync(forceAlign: IsFollowEnabled, isJump: true);
        }, canSync);

        ResumeFollowCommand = ReactiveCommand.Create(ResumeFollow, canSync);

        ToggleLineHighlightCommand = ReactiveCommand.Create(() =>
        {
            ShowActiveLineHighlight = !ShowActiveLineHighlight;
        }, canSync);

        TogglePlayheadCommand = ReactiveCommand.Create(() =>
        {
            ShowPlayhead = !ShowPlayhead;
        }, canSync);

        ToggleSplitViewCommand = ReactiveCommand.Create(
            () => _toggleSplitRequested.OnNext(Unit.Default),
            this.WhenAnyValue(x => x.CanToggleSplitView));

        this.WhenAnyValue(x => x.SelectedIndex)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(_ => PersistTablatureState())
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.Zoom)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(_ => PersistTablatureState())
            .DisposeWith(Disposables);

        this.WhenAnyValue(x => x.IsFollowEnabled, x => x.ShowActiveLineHighlight, x => x.ShowPlayhead)
            .Skip(1)
            .DistinctUntilChanged()
            .Subscribe(_ => PersistTablatureState())
            .DisposeWith(Disposables);

        SetUpHotkeys(hotkeyService);
    }

    /// <summary>
    /// Shows the media's pages and keeps its image list in sync with edits made here. Pages are
    /// tracked by image id because ones whose file is missing or unreadable are not displayed, so
    /// display positions don't line up with the stored list.
    /// </summary>
    public void Load(Song song, TablatureMedia media, TablatureMediaState? savedState = null)
    {
        _song = song;
        _media = media;
        HasSourceVideos = song.Media.OfType<VideoMediaBase>().Any();
        _pendingSavedState = ShouldPersistTablatureState ? savedState : null;
        _isStateRestored = false;
        _ = LoadStoredImagesAsync(media.ImageIds.ToList());
    }

    public async Task AppendPagesAsync(IReadOnlyList<Guid> newImageIds)
    {
        if (newImageIds.Count == 0 || _isDisposed)
            return;

        var loaded = await Task.Run(() => newImageIds
            .Select(id => (Id: id, Image: _imageStorageService.LoadImage(id)))
            .ToList());

        if (_isDisposed)
        {
            foreach (var (_, image) in loaded)
                image?.Dispose();

            return;
        }

        var firstAddedIndex = Images.Count;
        foreach (var (id, image) in loaded)
        {
            if (image != null)
                Images.Add(new TablatureImage(id, image));
        }

        if (Images.Count > firstAddedIndex)
            SelectedIndex = firstAddedIndex;

        RefreshSyncMetadata();
    }

    public void SetSyncedVideoPlayer(IMediaPlayerAdapter? adapter, string? videoTitle)
    {
        _syncedVideoSubs.Disposable = null;
        HasSyncedVideo = adapter != null;
        SyncedVideoTitle = videoTitle;
        _lastProcessedVideoSeconds = null;
        _lastScrolledLine = null;

        if (adapter == null)
        {
            _latestIsPlaying = false;
            PlaybackOverlay = null;
            IsFollowPausedByUser = false;
            return;
        }

        var subs = new CompositeDisposable();
        _syncedVideoSubs.Disposable = subs;

        adapter.IsPlaying
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(playing =>
            {
                _latestIsPlaying = playing;
                UpdatePlaybackSync(forceAlign: false, isJump: false);
            })
            .DisposeWith(subs);

        adapter.PlaybackRate
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(rate =>
            {
                _latestPlaybackRate = rate > 0 ? rate : 1.0;
                UpdatePlaybackSync(forceAlign: false, isJump: false);
            })
            .DisposeWith(subs);

        adapter.CurrentTime
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(time =>
            {
                var seconds = time.TotalSeconds;
                var isJump = _lastProcessedVideoSeconds is { } prev
                             && Math.Abs(seconds - prev) > _seekJumpThresholdSeconds;

                _latestVideoSeconds = seconds;
                _lastProcessedVideoSeconds = seconds;

                if (isJump && IsFollowEnabled && IsFollowPausedByUser)
                    IsFollowPausedByUser = false;

                UpdatePlaybackSync(forceAlign: isJump, isJump: isJump);
            })
            .DisposeWith(subs);
    }

    public void RefreshSyncMetadata()
    {
        var displayedIds = Images.Select(i => i.Id).ToList();
        _syncTimeline = TablatureSyncTimeline.Build(displayedIds, _media?.ExtractionMetadata);
        HasSyncMetadata = !_syncTimeline.IsEmpty;
        _lastScrolledLine = null;

        if (!HasSyncMetadata)
        {
            PlaybackOverlay = null;
            IsFollowPausedByUser = false;
            return;
        }

        UpdatePlaybackSync(forceAlign: false, isJump: false);
    }

    public void NotifyManualScroll()
    {
        if (IsFollowEnabled && HasSyncMetadata && HasSyncedVideo)
            IsFollowPausedByUser = true;
    }

    public void ResumeFollow()
    {
        if (!HasSyncMetadata || !HasSyncedVideo)
            return;

        IsFollowEnabled = true;
        IsFollowPausedByUser = false;
        _lastScrolledLine = null;
        UpdatePlaybackSync(forceAlign: true, isJump: true);
    }

    public TablatureLineHit? GetLineHitAt(int pageIndex, double normalizedY) =>
        _syncTimeline.HitTestLine(pageIndex, normalizedY);

    public void SeekToLine(int pageIndex, double normalizedY)
    {
        if (!HasSyncMetadata || !HasSyncedVideo)
            return;

        var hit = _syncTimeline.HitTestLine(pageIndex, normalizedY);
        if (hit == null)
            return;

        SeekToTimestamp(hit.PrimarySeekSeconds);
    }

    public void SeekToTimestamp(double seconds)
    {
        if (!HasSyncedVideo)
            return;

        if (IsFollowEnabled && IsFollowPausedByUser)
            IsFollowPausedByUser = false;

        _seekVideoRequested.OnNext(Math.Max(0, seconds));
    }

    private void UpdatePlaybackSync(bool forceAlign, bool isJump)
    {
        if (!HasSyncMetadata || !HasSyncedVideo)
        {
            PlaybackOverlay = null;
            return;
        }

        var match = _syncTimeline.ResolveAt(_latestVideoSeconds);
        if (match == null)
        {
            PlaybackOverlay = null;
            return;
        }

        var seg = match.Active;
        PlaybackOverlay = new TablaturePlaybackOverlay(
            PageIndex: seg.PageIndex,
            LineIndex: seg.LineIndex,
            NormalizedTopY: seg.NormalizedTopY,
            NormalizedBottomY: seg.NormalizedBottomY,
            NormalizedLeftX: seg.NormalizedLeftX,
            NormalizedRightX: seg.NormalizedRightX,
            EffectiveStartSeconds: seg.EffectiveStartSeconds,
            EffectiveEndSeconds: seg.EffectiveEndSeconds,
            AnchorVideoSeconds: match.IsInPreGap ? seg.EffectiveStartSeconds : _latestVideoSeconds,
            AnchorStopwatchTicks: Stopwatch.GetTimestamp(),
            IsPlaying: _latestIsPlaying && !match.IsInPreGap,
            PlaybackRate: _latestPlaybackRate,
            PlayheadKeyframes: seg.PlayheadKeyframes);

        if (!IsFollowEnabled || IsFollowPausedByUser)
            return;

        var lineKey = (seg.PageIndex, seg.LineIndex);
        if (forceAlign || _lastScrolledLine != lineKey)
        {
            _lastScrolledLine = lineKey;
            _followScrollRequested.OnNext(new TablatureFollowScrollRequest(
                seg.PageIndex,
                seg.NormalizedTopY,
                seg.NormalizedBottomY,
                forceAlign,
                isJump));
        }
    }

    public void CaptureState(TablatureMediaState target)
    {
        if (!_isStateRestored)
            return;

        target.SelectedImageId = CurrentImage?.Id;
        target.Zoom = Math.Round(Zoom, 3);
        target.FollowVideo = IsFollowEnabled;
        target.ShowLineHighlight = ShowActiveLineHighlight;
        target.ShowPlayhead = ShowPlayhead;
    }

    private void PersistTablatureState()
    {
        if (!_isStateRestored || _song == null || _media == null || !ShouldPersistTablatureState)
            return;

        var songId = _song.Id;
        var mediaId = _media.Id;
        var selectedImageId = CurrentImage?.Id;
        var zoom = Math.Round(Zoom, 3);
        var follow = IsFollowEnabled;
        var showHighlight = ShowActiveLineHighlight;
        var showPlayhead = ShowPlayhead;

        _songStateService.UpdateSongState(songId, state =>
        {
            var tabState = state.GetOrCreateTablatureState(mediaId);
            tabState.SelectedImageId = selectedImageId;
            tabState.Zoom = zoom;
            tabState.FollowVideo = follow;
            tabState.ShowLineHighlight = showHighlight;
            tabState.ShowPlayhead = showPlayhead;
        });
    }

    private async Task LoadStoredImagesAsync(IReadOnlyList<Guid> imageIds)
    {
        try
        {
            var loaded = await Task.Run(() => imageIds
                .Select(id => (Id: id, Image: _imageStorageService.LoadImage(id)))
                .ToList());

            // The tab may have closed while decoding; nothing would ever show or free these.
            if (_isDisposed)
            {
                foreach (var (_, image) in loaded)
                    image?.Dispose();
                return;
            }

            ShowImages(loaded);

            var unavailable = loaded.Count(x => x.Image == null);
            if (unavailable > 0)
                _notificationService.ShowWarning($"{unavailable} tablature page{(unavailable == 1 ? " is" : "s are")} missing or could not be read.");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError("Failed to load the tablature pages.", ex);
        }
    }

    private void ShowImages(IEnumerable<(Guid Id, Bitmap? Image)> images)
    {
        // Clear before disposing so the carousel stops drawing the old bitmaps first.
        var previous = Images.ToList();
        Images.Clear();

        foreach (var stale in previous)
        {
            stale.Image.Dispose();
        }

        foreach (var (id, image) in images)
        {
            if (image != null)
            {
                Images.Add(new TablatureImage(id, image));
            }
        }

        var restoredIndex = 0;
        var restoredZoom = TablatureZoom.Min;
        var restoredFollow = _settingsService.Current.TablatureFollowVideoByDefault;
        var restoredHighlight = _settingsService.Current.ShowTablatureLineHighlight;
        var restoredPlayhead = _settingsService.Current.ShowTablaturePlayhead;

        if (_pendingSavedState != null)
        {
            if (_pendingSavedState.SelectedImageId is { } savedImageId)
            {
                for (var i = 0; i < Images.Count; i++)
                {
                    if (Images[i].Id == savedImageId)
                    {
                        restoredIndex = i;
                        break;
                    }
                }
            }

            if (_pendingSavedState.Zoom is { } savedZoom)
                restoredZoom = TablatureZoom.Clamp(savedZoom);

            if (_pendingSavedState.FollowVideo is { } savedFollow)
                restoredFollow = savedFollow;

            if (_pendingSavedState.ShowLineHighlight is { } savedHighlight)
                restoredHighlight = savedHighlight;

            if (_pendingSavedState.ShowPlayhead is { } savedPlayhead)
                restoredPlayhead = savedPlayhead;

            _pendingSavedState = null;
        }

        SelectedIndex = restoredIndex;
        Zoom = restoredZoom;
        IsFollowEnabled = restoredFollow;
        ShowActiveLineHighlight = restoredHighlight;
        ShowPlayhead = restoredPlayhead;
        IsFollowPausedByUser = false;
        _isStateRestored = true;
        RefreshSyncMetadata();
    }

    public void ChangeImage(int direction)
    {
        var newIndex = SelectedIndex + direction;
        if (newIndex < 0 || newIndex >= Images.Count)
            return;

        if (IsFollowActivelyTracking)
            NotifyManualScroll();

        SelectedIndex = newIndex;
    }

    public async Task MoveImageAsync(int oldIndex, int newIndex)
    {
        if (oldIndex == newIndex)
            return;

        if (oldIndex < 0 || oldIndex >= Images.Count || newIndex < 0 || newIndex >= Images.Count)
            return;

        Images.Move(oldIndex, newIndex);
        SelectedIndex = newIndex;
        RefreshSyncMetadata();

        if (_media == null)
            return;

        TablaturePageOrder.MoveBesideDisplayedNeighbour(
            _media.ImageIds,
            Images[newIndex].Id,
            displayedNextId: newIndex + 1 < Images.Count ? Images[newIndex + 1].Id : null,
            displayedPreviousId: newIndex > 0 ? Images[newIndex - 1].Id : null);

        await SaveSongAsync();
    }

    private void SetUpHotkeys(IHotkeyService hotkeyService)
    {
        this.WhenActivated(d =>
        {
            // up or left arrow -> previous page
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Up), new KeyGesture(Key.Left)],
                PreviousImageCommand,
                scope: this
            ).DisposeWith(d);

            // down or right arrow -> next page
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.Down), new KeyGesture(Key.Right)],
                NextImageCommand,
                scope: this
            ).DisposeWith(d);

            // ctrl + V -> paste image
            hotkeyService.RegisterKey(
                new KeyGesture(Key.V, KeyModifiers.Control),
                HandleImagePasteCommand,
                scope: this
            ).DisposeWith(d);

            // ctrl + plus / minus / 0 -> zoom in / out / reset
            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.OemPlus, KeyModifiers.Control), new KeyGesture(Key.Add, KeyModifiers.Control)],
                ZoomInCommand,
                scope: this
            ).DisposeWith(d);

            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.OemMinus, KeyModifiers.Control), new KeyGesture(Key.Subtract, KeyModifiers.Control)],
                ZoomOutCommand,
                scope: this
            ).DisposeWith(d);

            hotkeyService.RegisterKeys(
                [new KeyGesture(Key.D0, KeyModifiers.Control), new KeyGesture(Key.NumPad0, KeyModifiers.Control)],
                ResetZoomCommand,
                scope: this
            ).DisposeWith(d);

            // F -> toggle follow video (or resume if paused by manual scroll)
            hotkeyService.RegisterKey(
                new KeyGesture(Key.F),
                ToggleFollowCommand,
                scope: this
            ).DisposeWith(d);

            // P -> toggle reconstructed playhead cursor
            hotkeyService.RegisterKey(
                new KeyGesture(Key.P),
                TogglePlayheadCommand,
                scope: this
            ).DisposeWith(d);
        });
    }

    private async Task AddImageFromClipboardAsync()
    {
        if (_song == null || _media == null)
            return;

        try
        {
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;

            var clipboard = desktop.MainWindow?.Clipboard;
            if (clipboard == null)
            {
                _loggingService.Error("No Clipboard object found when attempting to paste image");
                return;
            }

            if (await clipboard.GetDataAsync("PNG") is not byte[] imageData)
            {
                _notificationService.ShowWarning("No image found in clipboard. Try copying the image again.");
                return;
            }

            // Decoded first so data that isn't a readable image never reaches storage.
            Bitmap bitmap;
            using (var stream = new MemoryStream(imageData))
            {
                bitmap = new Bitmap(stream);
            }

            var imageId = Guid.NewGuid();
            try
            {
                await _imageStorageService.SaveImageAsync(imageData, imageId);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }

            _media.ImageIds.Add(imageId);

            Images.Add(new TablatureImage(imageId, bitmap));
            SelectedIndex = Images.Count - 1;

            await _songDataService.SaveSongAsync(_song);
            _notificationService.ShowSuccess("Image added successfully");
        }
        catch (Exception ex)
        {
            _notificationService.ShowError("Failed to add image. Please try again.", ex);
        }
    }

    private void ConfirmDeleteCurrentImage()
    {
        var image = CurrentImage;
        if (image == null)
            return;

        var confirmationVm = new ConfirmationModalViewModel
        {
            Prompt = $"Are you sure you want to delete page {SelectedIndex + 1}? The image file will be removed.",
            CancelCommand = ReactiveCommand.Create(_modalService.CloseModal)
        };

        confirmationVm.ConfirmCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            _modalService.CloseModal();
            await DeleteImageAsync(image);
        });

        _modalService.ShowModal(confirmationVm);
    }

    private async Task DeleteImageAsync(TablatureImage image)
    {
        var index = Images.IndexOf(image);
        if (index < 0)
            return;

        // Remove before disposing so the carousel drops the bitmap from its snapshot first.
        Images.RemoveAt(index);
        image.Image.Dispose();

        SelectedIndex = Math.Clamp(SelectedIndex, 0, Math.Max(0, Images.Count - 1));
        if (Images.Count == 0)
            IsManagingImages = false;

        if (_song == null || _media == null)
            return;

        _media.ImageIds.Remove(image.Id);
        if (_media.ExtractionMetadata != null)
            _media.ExtractionMetadata = _media.ExtractionMetadata.WithoutPage(image.Id);

        RefreshSyncMetadata();

        // The file goes only once the song no longer references it; if the save fails it stays,
        // so nothing on disk is lost while the song still points at it.
        if (!await SaveSongAsync())
            return;

        try
        {
            _imageStorageService.DeleteImage(image.Id);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to delete image file {image.Id}", ex);
        }
    }

    private async Task<bool> SaveSongAsync()
    {
        if (_song == null)
            return false;

        try
        {
            await _songDataService.SaveSongAsync(_song);
            return true;
        }
        catch (Exception ex)
        {
            _notificationService.ShowError("Failed to save the tablature changes.", ex);
            return false;
        }
    }

    private void RevealCurrentImage()
    {
        if (!TryGetCurrentImagePath(out var imagePath))
            return;

        try
        {
            ShellIntegration.RevealInFileBrowser(imagePath);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to reveal image at {imagePath}", ex);
            _notificationService.ShowError("Could not open the file location.");
        }
    }

    private void OpenCurrentImageInEditor()
    {
        if (!TryGetCurrentImagePath(out var imagePath))
            return;

        try
        {
            ShellIntegration.OpenWithDefaultApplication(imagePath);
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to open image at {imagePath}", ex);
            _notificationService.ShowError("Could not open the image. No application is associated with this file type.");
        }
    }

    /// <summary>
    /// Copies from the decoded bitmap rather than the stored file, so the page on screen is
    /// always what lands on the clipboard even if its file has since gone missing.
    /// </summary>
    private void CopyCurrentImageToClipboard()
    {
        var current = CurrentImage;
        if (current == null)
            return;

        try
        {
            if (!ClipboardImage.TrySetImage(current.Image))
            {
                _loggingService.Warning($"Clipboard refused the image for ID {current.Id}");
                _notificationService.ShowWarning("Could not copy the image. Another application is using the clipboard.");
                return;
            }

            _notificationService.ShowSuccess("Image copied to clipboard");
        }
        catch (Exception ex)
        {
            _loggingService.Error($"Failed to copy image with ID {current.Id} to the clipboard", ex);
            _notificationService.ShowError("Failed to copy the image. Please try again.");
        }
    }

    private TablatureImage? CurrentImage => Images.ElementAtOrDefault(SelectedIndex);

    private bool TryGetCurrentImagePath([NotNullWhen(true)] out string? imagePath)
    {
        imagePath = null;

        var current = CurrentImage;
        if (current == null)
            return false;

        if (!_imageStorageService.ImageExists(current.Id))
        {
            _loggingService.Warning($"Tablature image file is missing for ID {current.Id}");
            _notificationService.ShowWarning("This image is no longer on disk.");
            return false;
        }

        imagePath = _imageStorageService.GetImagePath(current.Id);
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (_isDisposed)
            return;

        if (disposing)
        {
            foreach (var image in Images)
            {
                image.Image.Dispose();
            }

            _extractFromVideoRequested.Dispose();
            _toggleSplitRequested.Dispose();
            _seekVideoRequested.Dispose();
            _followScrollRequested.Dispose();
        }

        _isDisposed = true;
        base.Dispose(disposing);
    }
}
