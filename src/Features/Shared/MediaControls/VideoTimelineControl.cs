using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Rehearse.Models;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;

namespace Rehearse.Features.Shared.MediaControls;

public class VideoTimelineControl : Control
{
    // --- Styled Properties ---
    public static readonly StyledProperty<TimeSpan> CurrentTimeProperty =
        AvaloniaProperty.Register<VideoTimelineControl, TimeSpan>(nameof(CurrentTime));

    public static readonly StyledProperty<TimeSpan> DurationProperty =
        AvaloniaProperty.Register<VideoTimelineControl, TimeSpan>(nameof(Duration));

    public static readonly StyledProperty<IEnumerable<LoopSection>?> LoopSectionsProperty =
        AvaloniaProperty.Register<VideoTimelineControl, IEnumerable<LoopSection>?>(nameof(LoopSections));

    public static readonly StyledProperty<IEnumerable<LoopSectionGroup>?> LoopGroupsProperty =
        AvaloniaProperty.Register<VideoTimelineControl, IEnumerable<LoopSectionGroup>?>(nameof(LoopGroups));

    public static readonly StyledProperty<IEnumerable<LoopSection>?> SelectedLoopSectionsProperty =
        AvaloniaProperty.Register<VideoTimelineControl, IEnumerable<LoopSection>?>(nameof(SelectedLoopSections));

    public static readonly StyledProperty<int> TickFiredCountProperty =
        AvaloniaProperty.Register<VideoTimelineControl, int>(nameof(TickFiredCount));

    public static readonly StyledProperty<bool> IsLastTickFiredProperty =
        AvaloniaProperty.Register<VideoTimelineControl, bool>(nameof(IsLastTickFired));

    public static readonly StyledProperty<IReadOnlyList<LoopSection>?> ExternalPreviewedLoopSectionsProperty =
        AvaloniaProperty.Register<VideoTimelineControl, IReadOnlyList<LoopSection>?>(nameof(ExternalPreviewedLoopSections));

    public static readonly StyledProperty<bool> IsLockedProperty =
        AvaloniaProperty.Register<VideoTimelineControl, bool>(nameof(IsLocked));

    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<VideoTimelineControl, bool>(nameof(IsPlaying));

    public static readonly StyledProperty<double> PlaybackRateProperty =
        AvaloniaProperty.Register<VideoTimelineControl, double>(nameof(PlaybackRate), 1.0);

    public TimeSpan CurrentTime
    {
        get => GetValue(CurrentTimeProperty);
        set => SetValue(CurrentTimeProperty, value);
    }

    public TimeSpan Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public IEnumerable<LoopSection>? LoopSections
    {
        get => GetValue(LoopSectionsProperty);
        set => SetValue(LoopSectionsProperty, value);
    }

    public IEnumerable<LoopSectionGroup>? LoopGroups
    {
        get => GetValue(LoopGroupsProperty);
        set => SetValue(LoopGroupsProperty, value);
    }

    public IEnumerable<LoopSection>? SelectedLoopSections
    {
        get => GetValue(SelectedLoopSectionsProperty);
        set => SetValue(SelectedLoopSectionsProperty, value);
    }

    public int TickFiredCount
    {
        get => GetValue(TickFiredCountProperty);
        set => SetValue(TickFiredCountProperty, value);
    }

    public bool IsLastTickFired
    {
        get => GetValue(IsLastTickFiredProperty);
        set => SetValue(IsLastTickFiredProperty, value);
    }

    public IReadOnlyList<LoopSection>? ExternalPreviewedLoopSections
    {
        get => GetValue(ExternalPreviewedLoopSectionsProperty);
        set => SetValue(ExternalPreviewedLoopSectionsProperty, value);
    }

    public bool IsLocked
    {
        get => GetValue(IsLockedProperty);
        set => SetValue(IsLockedProperty, value);
    }

    public bool IsPlaying
    {
        get => GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public double PlaybackRate
    {
        get => GetValue(PlaybackRateProperty);
        set => SetValue(PlaybackRateProperty, value);
    }

    // --- Events ---
    public event EventHandler<TimeSpan>? SeekRequested;
    public event EventHandler<LoopSection>? LoopSectionClicked;
    public event EventHandler<IReadOnlyList<LoopSection>?>? PreviewedSectionsChanged;
    public event EventHandler<double>? StartTimeWheelRequested;
    public event EventHandler<double>? EndTimeWheelRequested;
    public event EventHandler<TimeSpan>? StartTimeDragMoved;
    public event EventHandler<TimeSpan>? EndTimeDragMoved;
    public event EventHandler? MarkerDragCompleted;

    // --- Layout constants ---
    private const double _trackHeight = 16.9;
    private const double _playheadWidth = 4;
    private const double _markerOverhang = 11.9;
    private const double _markerWidth = 3.1;
    private const double _trackPadX = 13.8; // Horizontal inset: track stays visually padded; glow fills the full control width

    // Group bracket band sits below the track + markers, below the bottom time label.
    private const double _groupBracketGap = 4.0;
    private const double _groupBracketHeight = 5.0;

    // Overview strip: a full-duration miniature below the track. Its band is carved off the control
    // height before the track is centred. The gaps either side of the strip are both its breathing
    // room and its grab margin — the whole band is clickable, so the bar can be caught a few pixels
    // above or below what it actually paints.
    //
    // The strip is an inset well, drawn whether or not there is a window to show in it, so zooming
    // fills a container that was already on screen. Its height allows for the rim, leaving an
    // interior the weight the bar had before it was given one.
    private const double _overviewHeight = 12.0;
    private const double _overviewGap = 5.0;
    private const double _overviewBottomGap = 8.0;
    private const double _overviewBandHeight = _overviewGap + _overviewHeight + _overviewBottomGap;
    private const double _overviewRimThickness = 1.0;

    // Squarer than the track's pill, so the two never read as a pair of sibling tracks.
    private const double _overviewRadius = 2.0;
    private const double _overviewWindowEdgeWidth = 1.0;

    // The strip's playhead overhangs the well the way the track's overhangs the track. The overhang
    // is kept under the smaller of the two band gaps, so it neither reaches up toward the group
    // brackets nor out of the band that makes the strip grabbable.
    private const double _overviewPlayheadWidth = 3.0;
    private const double _overviewPlayheadOverhang = 4.0;

    // Spans narrower than this would vanish entirely, so they are widened to stay visible.
    private const double _minBarWidth = 1.0;

    private const double _viewEpsilon = 1e-6;

    // Half-width of a boundary marker's grab zone on the track.
    private const double _markerGrabTolerance = 6.0;

    // Matches the smallest loop MediaControlsViewModel will construct, so the tightest usable
    // selection can always fill the track and zooming further would buy nothing.
    private const double _minVisibleSeconds = 0.5;
    private const double _zoomStep = 1.25;

    // How far inside the new window a page-jump lands the playhead.
    private const double _followLeadFraction = 0.1;

    // Fraction of the track one wheel notch pans by.
    private const double _wheelPanFraction = 0.15;

    private const double _zoomToLoopPadFraction = 0.15;
    private const double _zoomToLoopMinPadSeconds = 0.5;
    private const double _framedEpsilon = 1e-3;

    private static readonly Color _multiSelectColor = Color.FromArgb(255, 64, 196, 255);
    private static readonly Color _playedFillColor = Color.FromArgb(90, 220, 210, 200);
    private static readonly Color _glowColor = Colors.White;

    // The overview dims what falls outside the view window rather than lightening what falls inside,
    // so the bright stretch of the strip is always the stretch the track above is showing.
    private static readonly Color _overviewWellColor = Color.FromRgb(0x1D, 0x1A, 0x18);
    private static readonly Color _overviewRimColor = Color.FromRgb(0x40, 0x3C, 0x3A);
    private static readonly Color _overviewEmptyRimColor = Color.FromArgb(150, 0x40, 0x3C, 0x3A);
    private static readonly Color _overviewScrimColor = Color.FromArgb(140, 0x1D, 0x1A, 0x18);
    private static readonly Color _overviewWindowEdgeColor = Color.FromArgb(235, 255, 255, 255);

    private const byte _markerAlphaNoActiveSection = 180;
    private const byte _markerAlphaOtherActiveSection = 110;
    private const byte _barFillAlphaNoActiveSection = 160;
    private const byte _barFillAlphaOtherActiveSection = 90;

    // A notch below the track's active fill: inside the window the sections still read as the
    // quieter copy, and the scrim takes the ones outside it down from here.
    private const byte _overviewSectionAlpha = 200;

    // --- State ---
    private bool _isScrubbing;
    private double _displayFraction;
    private double? _previewFraction;
    private DispatcherTimer? _previewClearTimer;
    private readonly List<(Rect Bounds, LoopSection Section)> _sectionBodyHits = [];
    private readonly List<(Rect Bounds, bool IsStart)> _timeLabelHits = [];
    private readonly List<(Rect Bounds, bool IsStart)> _markerHits = [];
    private bool _isDraggingMarker;
    private bool _isDraggingStartMarker;

    // --- Viewport state ---
    // The visible window over the media, in seconds. A _viewSpan of 0 reads as "the whole
    // duration"; every mutation goes through SetViewport so the clamping rules live in one place.
    private double _viewStart;
    private double _viewSpan;
    private bool _followSuspended;
    private bool _isPanning;
    // Panning tracks the previous pointer x rather than the gesture origin, so dragging past a
    // clamped edge and back resumes immediately instead of eating the overshoot first.
    private double _panLastX;
    private bool _isDraggingOverview;
    private double _overviewGrabOffset;

    // --- Collection subscriptions ---
    private INotifyCollectionChanged? _sectionsCollection;
    private INotifyCollectionChanged? _selectedCollection;
    private INotifyCollectionChanged? _groupsCollection;
    private readonly List<(LoopSection Section, PropertyChangedEventHandler Handler)> _sectionSubs = [];
    private readonly Dictionary<LoopSectionGroup, (PropertyChangedEventHandler Prop, NotifyCollectionChangedEventHandler Sections)> _groupSubs = new();

    // --- Glow animation state ---
    private double _glowIntensity;
    private DispatcherTimer? _glowTimer;
    private DateTime _glowPulseStart;
    private const double _glowDurationMs = 150;

    // --- Playhead interpolation state ---
    // The audio engine reports CurrentTime ~every 250ms; between syncs we predict
    // the playhead position forward using a stopwatch so motion stays smooth at ~60fps.
    private DispatcherTimer? _interpTimer;
    private readonly Stopwatch _interpStopwatch = new();
    private TimeSpan _interpBaselineTime;
    private const double _interpIntervalMs = 16;

    // --- Computed layout ---
    // Floored at 1: the projection divides by width, and Bounds is empty during initial layout.
    private double TrackWidth => Math.Max(1, Bounds.Width - _trackPadX * 2);

    private TimelineProjection TrackProjection =>
        new(_trackPadX, TrackWidth, _viewStart, VisibleSpanSeconds);

    /// <summary>The full-duration projection the overview strip renders through.</summary>
    private TimelineProjection OverviewProjection =>
        new(_trackPadX, TrackWidth, 0, Math.Max(Duration.TotalSeconds, _viewEpsilon));

    private double VisibleSpanSeconds
    {
        get
        {
            var dur = Duration.TotalSeconds;
            if (dur <= 0)
                return _viewEpsilon;
            return _viewSpan > 0 ? Math.Min(_viewSpan, dur) : dur;
        }
    }

    private bool IsZoomed =>
        Duration.TotalSeconds > 0 && VisibleSpanSeconds < Duration.TotalSeconds - _viewEpsilon;

    private bool IsGestureActive =>
        _isScrubbing || _isDraggingMarker || _isPanning || _isDraggingOverview;

    /// <summary>
    /// Clamp order matters: the span is settled first, then the start against the room it leaves.
    /// The other order lets a pan drift past the media at full zoom-out.
    /// </summary>
    private (double Start, double Span) ClampViewport(double start, double span)
    {
        var dur = Duration.TotalSeconds;
        span = Math.Clamp(span, Math.Min(_minVisibleSeconds, dur), dur);
        start = Math.Clamp(start, 0, dur - span);
        return (start, span);
    }

    private void SetViewport(double start, double span)
    {
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
        {
            _viewStart = 0;
            _viewSpan = 0;
            return;
        }

        (start, span) = ClampViewport(start, span);

        // Follow calls this every frame, so settling silently is what keeps it from repainting.
        if (Math.Abs(start - _viewStart) < _viewEpsilon && Math.Abs(span - _viewSpan) < _viewEpsilon)
            return;

        _viewStart = start;
        _viewSpan = span;
        InvalidateVisual();
    }

    private void ResetViewport()
    {
        _followSuspended = false;
        SetViewport(0, Duration.TotalSeconds);
    }

    // The band the strip owns for input, which is taller than the bar it paints.
    private double OverviewBandTop => Bounds.Height - _overviewBandHeight;

    private double OverviewTop => OverviewBandTop + _overviewGap;

    /// <summary>
    /// Pages the window along when the drawn playhead leaves it. Reads _displayFraction rather than
    /// CurrentTime so the page turns as the playhead actually crosses rather than at the next engine
    /// sync, and never writes it back, so the interpolation loop is left entirely alone.
    /// </summary>
    private void UpdateFollow()
    {
        // While the user is working the viewport by hand, following stays out of it entirely.
        // Engine time keeps arriving mid-gesture, and without this the re-arm below would fire the
        // moment a drag passed over the playhead and then immediately drag the view back.
        if (IsGestureActive)
            return;

        var dur = Duration.TotalSeconds;
        if (dur <= 0 || !IsZoomed)
            return;

        var head = _displayFraction * dur;
        var span = VisibleSpanSeconds;
        var inView = head >= _viewStart && head <= _viewStart + span;

        if (_followSuspended)
        {
            // Playback catching back up to the window re-arms following on its own.
            if (inView)
                _followSuspended = false;
            return;
        }

        if (inView)
            return;

        // Leaving to the right pages forward; a loop restart leaving to the left pages back. Both
        // land the playhead one lead-in inside the new window, so one expression covers them.
        SetViewport(head - span * _followLeadFraction, span);
    }

    /// <summary>
    /// Scales the window about the time under the cursor. A factor above 1 widens it (zoom out).
    /// </summary>
    private void ZoomAt(double pointerX, double factor)
    {
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return;

        var p = TrackProjection;
        var newSpan = ClampViewport(_viewStart, p.Span * factor).Span;

        // Without this, scrolling on at the zoom limit keeps recomputing the start and quietly
        // turns further notches into a pan toward the cursor.
        if (Math.Abs(newSpan - p.Span) < _viewEpsilon)
            return;

        var anchorSeconds = Math.Clamp(p.SecondsFromX(pointerX), 0, dur);
        var anchorFraction = Math.Clamp((pointerX - p.X) / p.Width, 0, 1);

        _followSuspended = true;
        SetViewport(anchorSeconds - anchorFraction * newSpan, newSpan);
    }

    /// <summary>
    /// Frames the current selection with a little room either side, or returns to the full view if
    /// it is already framed.
    /// </summary>
    public void ToggleZoomToSelection()
    {
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return;

        var selected = (SelectedLoopSections ?? [])
            .Where(s => s.StartTime.HasValue && s.EndTime.HasValue)
            .ToList();

        if (selected.Count == 0)
        {
            ResetViewport();
            return;
        }

        var start = selected.Min(s => s.StartTime!.Value).TotalSeconds;
        var end = selected.Max(s => s.EndTime!.Value).TotalSeconds;
        var pad = Math.Max((end - start) * _zoomToLoopPadFraction, _zoomToLoopMinPadSeconds);

        // Compared against the clamped target, not the raw one: a loop near the start has its padded
        // start clamped to zero, and comparing raw values would mean this never toggled back.
        var (targetStart, targetSpan) = ClampViewport(start - pad, end - start + pad * 2);
        if (Math.Abs(targetStart - _viewStart) < _framedEpsilon
            && Math.Abs(targetSpan - VisibleSpanSeconds) < _framedEpsilon)
        {
            ResetViewport();
            return;
        }

        _followSuspended = true;
        SetViewport(targetStart, targetSpan);
    }

    private void PanByPixels(double dx)
    {
        var p = TrackProjection;
        _followSuspended = true;
        SetViewport(_viewStart - dx / p.Width * p.Span, p.Span);
    }

    /// <summary>
    /// Grabbing inside the window drags it from where it was taken; grabbing outside recentres it
    /// on the press first, so a click anywhere on the strip jumps there.
    /// </summary>
    private void BeginOverviewDrag(double x)
    {
        var span = VisibleSpanSeconds;
        var t = OverviewProjection.SecondsFromX(x);

        _overviewGrabOffset = t >= _viewStart && t <= _viewStart + span ? t - _viewStart : span / 2;
        _isDraggingOverview = true;
        _followSuspended = true;
        UpdateOverviewDrag(x);
    }

    private void UpdateOverviewDrag(double x) =>
        SetViewport(OverviewProjection.SecondsFromX(x) - _overviewGrabOffset, VisibleSpanSeconds);

    static VideoTimelineControl()
    {
        AffectsRender<VideoTimelineControl>(
            CurrentTimeProperty, DurationProperty,
            LoopSectionsProperty, SelectedLoopSectionsProperty,
            LoopGroupsProperty,
            ExternalPreviewedLoopSectionsProperty,
            IsLockedProperty);

        FocusableProperty.OverrideDefaultValue<VideoTimelineControl>(false);
        ClipToBoundsProperty.OverrideDefaultValue<VideoTimelineControl>(false);
        CursorProperty.OverrideDefaultValue<VideoTimelineControl>(new Cursor(StandardCursorType.Hand));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if ((change.Property == CurrentTimeProperty || change.Property == DurationProperty) && !_isScrubbing)
        {
            var dur = Duration.TotalSeconds;
            _displayFraction = dur > 0 ? CurrentTime.TotalSeconds / dur : 0;

            if (change.Property == CurrentTimeProperty)
            {
                _interpBaselineTime = CurrentTime;
                _interpStopwatch.Restart();
                UpdateFollow();
            }
            else
            {
                // A different video: the old window means nothing against the new duration.
                _isPanning = false;
                _isDraggingOverview = false;
                ResetViewport();
            }
        }
        else if (change.Property == IsPlayingProperty)
        {
            if (IsPlaying)
                StartInterpolation();
            else
                StopInterpolation();
        }
        else if (change.Property == PlaybackRateProperty)
        {
            // Re-baseline so the new rate applies from "now" without a jump.
            var dur = Duration.TotalSeconds;
            _interpBaselineTime = dur > 0
                ? TimeSpan.FromSeconds(Math.Clamp(_displayFraction * dur, 0, dur))
                : CurrentTime;
            _interpStopwatch.Restart();
        }
        else if (change.Property == LoopSectionsProperty)
        {
            DetachSectionsCollection();
            _sectionsCollection = change.NewValue as INotifyCollectionChanged;
            AttachSectionsCollection(change.NewValue as IEnumerable<LoopSection>);
        }
        else if (change.Property == LoopGroupsProperty)
        {
            DetachGroupsCollection();
            _groupsCollection = change.NewValue as INotifyCollectionChanged;
            AttachGroupsCollection(change.NewValue as IEnumerable<LoopSectionGroup>);
        }
        else if (change.Property == SelectedLoopSectionsProperty)
        {
            if (_selectedCollection != null)
                _selectedCollection.CollectionChanged -= OnInvalidatingCollectionChange;

            _selectedCollection = change.NewValue as INotifyCollectionChanged;
            if (_selectedCollection != null)
                _selectedCollection.CollectionChanged += OnInvalidatingCollectionChange;

            _previewFraction = null;
            _previewClearTimer?.Stop();
            NotifyPreviewedSections();
        }
        else if (change.Property == TickFiredCountProperty)
        {
            TriggerGlowPulse();
        }
    }

    // --- Glow animation ---

    private void TriggerGlowPulse()
    {
        _glowIntensity = 1.0;
        _glowPulseStart = DateTime.UtcNow;

        _glowTimer ??= new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _glowTimer.Tick -= OnGlowTimerTick;
        _glowTimer.Tick += OnGlowTimerTick;

        _glowTimer.Start();
        InvalidateVisual();
    }

    private void OnGlowTimerTick(object? sender, EventArgs e)
    {
        var elapsed = (DateTime.UtcNow - _glowPulseStart).TotalMilliseconds;
        _glowIntensity = Math.Max(0, 1.0 - elapsed / _glowDurationMs);
        InvalidateVisual();
        if (_glowIntensity <= 0)
            _glowTimer!.Stop();
    }

    // --- Playhead interpolation ---

    private void StartInterpolation()
    {
        _interpBaselineTime = CurrentTime;
        _interpStopwatch.Restart();

        _interpTimer ??= new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(_interpIntervalMs)
        };
        _interpTimer.Tick -= OnInterpTimerTick;
        _interpTimer.Tick += OnInterpTimerTick;
        _interpTimer.Start();
    }

    private void StopInterpolation()
    {
        _interpTimer?.Stop();
        _interpStopwatch.Reset();

        // Snap to the real synced position so we don't leave a stale prediction on screen.
        var dur = Duration.TotalSeconds;
        _displayFraction = dur > 0 ? CurrentTime.TotalSeconds / dur : 0;
        UpdateFollow();
        InvalidateVisual();
    }

    private void OnInterpTimerTick(object? sender, EventArgs e)
    {
        if (IsGestureActive)
            return;

        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return;

        var elapsedSec = _interpStopwatch.Elapsed.TotalSeconds * PlaybackRate;
        var predicted = Math.Clamp(_interpBaselineTime.TotalSeconds + elapsedSec, 0, dur);

        _displayFraction = predicted / dur;
        UpdateFollow();
        InvalidateVisual();
    }

    // --- Collection subscription management ---

    private void AttachSectionsCollection(IEnumerable<LoopSection>? sections)
    {
        if (_sectionsCollection != null)
            _sectionsCollection.CollectionChanged += OnSectionsCollectionChanged;
        if (sections != null)
            foreach (var s in sections) SubscribeSection(s);
    }

    private void DetachSectionsCollection()
    {
        if (_sectionsCollection != null)
            _sectionsCollection.CollectionChanged -= OnSectionsCollectionChanged;
        foreach (var (section, handler) in _sectionSubs)
            section.PropertyChanged -= handler;
        _sectionSubs.Clear();
    }

    private void SubscribeSection(LoopSection section)
    {
        PropertyChangedEventHandler handler = (_, _) => InvalidateVisual();
        section.PropertyChanged += handler;
        _sectionSubs.Add((section, handler));
    }

    private void UnsubscribeSection(LoopSection section)
    {
        var idx = _sectionSubs.FindIndex(x => x.Section == section);
        if (idx < 0) return;
        section.PropertyChanged -= _sectionSubs[idx].Handler;
        _sectionSubs.RemoveAt(idx);
    }

    private void OnSectionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (LoopSection s in e.OldItems) UnsubscribeSection(s);
        if (e.NewItems != null) foreach (LoopSection s in e.NewItems) SubscribeSection(s);
        InvalidateVisual();
    }

    private void AttachGroupsCollection(IEnumerable<LoopSectionGroup>? groups)
    {
        if (_groupsCollection != null)
            _groupsCollection.CollectionChanged += OnGroupsCollectionChanged;
        if (groups != null)
            foreach (var g in groups) SubscribeGroup(g);
    }

    private void DetachGroupsCollection()
    {
        if (_groupsCollection != null)
            _groupsCollection.CollectionChanged -= OnGroupsCollectionChanged;
        foreach (var (group, (prop, secs)) in _groupSubs.ToList())
        {
            group.PropertyChanged -= prop;
            group.Sections.CollectionChanged -= secs;
        }
        _groupSubs.Clear();
    }

    private void SubscribeGroup(LoopSectionGroup g)
    {
        if (_groupSubs.ContainsKey(g)) return;
        PropertyChangedEventHandler prop = (_, _) => InvalidateVisual();
        NotifyCollectionChangedEventHandler secs = (_, _) => InvalidateVisual();
        g.PropertyChanged += prop;
        g.Sections.CollectionChanged += secs;
        _groupSubs[g] = (prop, secs);
    }

    private void UnsubscribeGroup(LoopSectionGroup g)
    {
        if (!_groupSubs.TryGetValue(g, out var handlers)) return;
        g.PropertyChanged -= handlers.Prop;
        g.Sections.CollectionChanged -= handlers.Sections;
        _groupSubs.Remove(g);
    }

    private void OnGroupsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (LoopSectionGroup g in e.OldItems) UnsubscribeGroup(g);
        if (e.NewItems != null) foreach (LoopSectionGroup g in e.NewItems) SubscribeGroup(g);
        InvalidateVisual();
    }

    private void OnInvalidatingCollectionChange(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _previewFraction = null;
        _previewClearTimer?.Stop();
        NotifyPreviewedSections();
        InvalidateVisual();
    }

    private void ResetPreviewClearTimer()
    {
        _previewClearTimer ??= new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _previewClearTimer.Tick -= OnPreviewClearTimerTick;
        _previewClearTimer.Tick += OnPreviewClearTimerTick;
        _previewClearTimer.Stop();
        _previewClearTimer.Start();
    }

    private void OnPreviewClearTimerTick(object? sender, EventArgs e)
    {
        _previewClearTimer!.Stop();
        _previewFraction = null;
        NotifyPreviewedSections();
        InvalidateVisual();
    }

    /// <summary>
    /// Detaching tears every subscription down, so re-attaching the same instance — a tab reorder
    /// recycles containers rather than rebuilding them — has to put them back, or the timeline
    /// silently stops repainting when sections are edited.
    /// </summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Detach first: the attach helpers append unconditionally, so a double attach would leave
        // duplicate handlers behind.
        DetachSectionsCollection();
        _sectionsCollection = LoopSections as INotifyCollectionChanged;
        AttachSectionsCollection(LoopSections);

        DetachGroupsCollection();
        _groupsCollection = LoopGroups as INotifyCollectionChanged;
        AttachGroupsCollection(LoopGroups);

        if (_selectedCollection != null)
        {
            _selectedCollection.CollectionChanged -= OnInvalidatingCollectionChange;
            _selectedCollection.CollectionChanged += OnInvalidatingCollectionChange;
        }

        if (IsPlaying)
            StartInterpolation();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachSectionsCollection();
        DetachGroupsCollection();
        if (_selectedCollection != null)
            _selectedCollection.CollectionChanged -= OnInvalidatingCollectionChange;
        _glowTimer?.Stop();
        _previewClearTimer?.Stop();
        _interpTimer?.Stop();
    }

    // --- Rendering ---

    public override void Render(DrawingContext ctx)
    {
        _sectionBodyHits.Clear();
        _timeLabelHits.Clear();
        _markerHits.Clear();

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var dur = Duration.TotalSeconds;
        var p = TrackProjection;
        var tw = p.Width;
        var tx = p.X;
        var trackAreaH = h - _overviewBandHeight;
        var trackY = (trackAreaH - _trackHeight) / 2;
        var trackCY = trackAreaH / 2;

        var sections = LoopSections?.ToList() ?? [];
        var selectedList = BuildSelectedList(sections, dur);
        var selectedSet = selectedList.ToHashSet();
        var mergedSpan = ComputeMergedSpan(selectedList);

        if (_glowIntensity > 0)
            DrawGlow(ctx, w, trackY, _glowColor);

        ctx.DrawRectangle(Brushes.Transparent, null,
            new Rect(tx, trackY - (_markerOverhang + 5.0), tw, _trackHeight + (_markerOverhang + 5.0) * 2));

        ctx.DrawRectangle(
            new SolidColorBrush(Color.FromRgb(0x40, 0x3C, 0x3A)),
            null,
            new Rect(tx, trackY, tw, _trackHeight),
            _trackHeight / 2, _trackHeight / 2);

        LoopSection? hoveredSection = null;
        if (_previewFraction.HasValue && selectedList.Count > 1 && dur > 0)
        {
            var hoverTime = TimeSpan.FromSeconds(_previewFraction.Value * dur);
            hoveredSection = sections.FirstOrDefault(s =>
                !selectedSet.Contains(s) &&
                s.StartTime.HasValue && s.EndTime.HasValue &&
                hoverTime >= s.StartTime.Value &&
                hoverTime <= s.EndTime.Value);
        }

        // Everything that is positioned by time is clipped to the track column, so content scrolled
        // out of the window cannot escape sideways. The glow, the readout and the overview strip
        // are positioned by the control instead, and stay outside.
        using (ctx.PushClip(new Rect(tx, 0, tw, trackAreaH)))
        {
            DrawSectionFills(ctx, sections, selectedList, selectedSet, mergedSpan, hoveredSection, p, trackY);

            var playedRight = p.ClampX(p.XFromSeconds(_displayFraction * dur));
            if (playedRight > p.X)
            {
                ctx.DrawRectangle(
                    new SolidColorBrush(_playedFillColor),
                    null,
                    new Rect(p.X, trackY, playedRight - p.X, _trackHeight),
                    _trackHeight / 2, _trackHeight / 2);
            }

            DrawSectionMarkers(ctx, sections, selectedList, selectedSet, mergedSpan, hoveredSection, p, trackY, trackCY);

            DrawGroupBrackets(ctx, p, trackY, selectedSet);

            DrawPlayhead(ctx, p, trackY);

            DrawLoopTimingLabels(ctx, selectedList, mergedSpan, p, trackY);
        }

        DrawTimeLabel(ctx, dur, w, trackAreaH, tx, tw);

        // Hit testing follows what was drawn, not the control's bounds, so the strip's grab margin
        // only exists if something occupies it. Same trick as the marker band above.
        ctx.DrawRectangle(Brushes.Transparent, null,
            new Rect(tx, OverviewBandTop, tw, _overviewBandHeight));

        DrawOverviewStrip(ctx, sections, dur);
    }

    private List<LoopSection> BuildSelectedList(List<LoopSection> sections, double dur)
    {
        var selectedSections = (SelectedLoopSections ?? []).ToList();

        if (_previewFraction.HasValue && dur > 0)
        {
            if (selectedSections.Count > 1)
                return selectedSections;

            var hoverTime = TimeSpan.FromSeconds(_previewFraction.Value * dur);
            return [.. sections.Where(s => s.StartTime.HasValue && s.EndTime.HasValue
                            && hoverTime >= s.StartTime.Value
                            && hoverTime <= s.EndTime.Value)];
        }
        if (ExternalPreviewedLoopSections is { Count: > 0 })
            return [.. ExternalPreviewedLoopSections];
        return selectedSections;
    }

    private void NotifyPreviewedSections()
    {
        if (!_previewFraction.HasValue)
        {
            PreviewedSectionsChanged?.Invoke(this, null);
            return;
        }
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
        {
            PreviewedSectionsChanged?.Invoke(this, null);
            return;
        }
        var previewTime = TimeSpan.FromSeconds(_previewFraction.Value * dur);
        var sections = LoopSections?.ToList() ?? [];
        var previewed = sections.Where(s => s.StartTime.HasValue && s.EndTime.HasValue
            && previewTime >= s.StartTime.Value
            && previewTime <= s.EndTime.Value).ToList();
        PreviewedSectionsChanged?.Invoke(this, previewed.Count > 0 ? previewed : null);
    }

    private static (TimeSpan Start, TimeSpan End)? ComputeMergedSpan(List<LoopSection> selectedList)
    {
        if (selectedList.Count <= 1) return null;
        var valid = selectedList.Where(s => s.StartTime.HasValue && s.EndTime.HasValue).ToList();
        if (valid.Count == 0) return null;
        return (valid.Min(s => s.StartTime!.Value), valid.Max(s => s.EndTime!.Value));
    }

    private static bool IsEncapsulated(LoopSection s, (TimeSpan Start, TimeSpan End)? mergedSpan) =>
        mergedSpan.HasValue && s.StartTime.HasValue && s.EndTime.HasValue &&
        s.StartTime.Value >= mergedSpan.Value.Start && s.EndTime.Value <= mergedSpan.Value.End;

    private static void DrawSectionFills(DrawingContext ctx, List<LoopSection> sections,
        List<LoopSection> selectedList, HashSet<LoopSection> selectedSet,
        (TimeSpan Start, TimeSpan End)? mergedSpan, LoopSection? hoveredSection,
        in TimelineProjection p, double trackY)
    {
        bool isMultiSelect = selectedList.Count > 1;
        bool anyActive = selectedList.Count > 0;
        byte inactiveFillAlpha = anyActive ? _barFillAlphaOtherActiveSection : _barFillAlphaNoActiveSection;

        for (int i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (!IsDrawable(section, p))
                continue;
            if (selectedSet.Contains(section)) continue;
            if (IsEncapsulated(section, mergedSpan)) continue;
            if (section == hoveredSection) continue;

            DrawSectionFill(ctx, section, p, trackY, _trackHeight, alpha: inactiveFillAlpha);
        }

        if (isMultiSelect && mergedSpan.HasValue)
        {
            for (int i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                if (!selectedSet.Contains(section)) continue;
                if (!IsDrawable(section, p))
                    continue;
                DrawSectionFill(ctx, section, p, trackY, _trackHeight, alpha: 80);
            }

            if (p.Intersects(mergedSpan.Value.Start, mergedSpan.Value.End))
            {
                var (xMs, xMe) = BarExtent(p, mergedSpan.Value.Start, mergedSpan.Value.End);
                ctx.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb(210, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B)),
                    null,
                    new Rect(xMs, trackY - 3.1, xMe - xMs, _trackHeight + 6.3));
            }

            if (hoveredSection != null && IsDrawable(hoveredSection, p)
                && !IsEncapsulated(hoveredSection, mergedSpan))
                DrawSectionFill(ctx, hoveredSection, p, trackY - 3.1, _trackHeight + 6.2, alpha: 215);
        }
        else if (selectedList.Count == 1)
        {
            var section = selectedList[0];
            if (IsDrawable(section, p))
                DrawSectionFill(ctx, section, p, trackY - 3.1, _trackHeight + 6.2, alpha: 215);
        }
    }

    /// <summary>
    /// A section is drawable when it has both bounds and overlaps the visible band. A degenerate
    /// span (no media loaded) collapses to the epsilon floor and draws nothing.
    /// </summary>
    private static bool IsDrawable(LoopSection section, in TimelineProjection p) =>
        p.Span > _viewEpsilon
        && section.StartTime.HasValue && section.EndTime.HasValue
        && p.Intersects(section.StartTime.Value, section.EndTime.Value);

    private void DrawSectionMarkers(DrawingContext ctx, List<LoopSection> sections,
        List<LoopSection> selectedList, HashSet<LoopSection> selectedSet,
        (TimeSpan Start, TimeSpan End)? mergedSpan, LoopSection? hoveredSection,
        in TimelineProjection p, double trackY, double trackCY)
    {
        var markerTop = trackY - _markerOverhang;
        var markerHeight = _trackHeight + _markerOverhang * 2;
        var activeMarkerTop = trackY - (_markerOverhang + 5.0);
        var activeMarkerHeight = _trackHeight + (_markerOverhang + 5.0) * 2;
        bool isMultiSelect = selectedList.Count > 1;
        bool anyActive = selectedList.Count > 0;
        byte inactiveMarkerAlpha = anyActive ? _markerAlphaOtherActiveSection : _markerAlphaNoActiveSection;

        // First pass: inactive markers and hit rects
        for (int i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (!IsDrawable(section, p))
                continue;

            var baseColor = section.SectionColor;
            // Bar extent, so the hit rect matches what is actually painted rather than extending
            // off past the visible band.
            var (xStart, xEnd) = BarExtent(p, section.StartTime!.Value, section.EndTime!.Value);

            var hitRect = new Rect(xStart, activeMarkerTop, xEnd - xStart, activeMarkerHeight);
            _sectionBodyHits.Add((hitRect, section));

            bool isSelected = selectedSet.Contains(section);
            if (isSelected || IsEncapsulated(section, mergedSpan) || section == hoveredSection) continue;

            // Markers draw at their true position, not the clamped one, so an off-screen boundary
            // is discarded by the clip instead of piling up on the track edge.
            var mStart = p.XFromTime(section.StartTime.Value);
            var mEnd = p.XFromTime(section.EndTime.Value);
            DrawMarker(ctx, mStart, markerTop, markerHeight, trackCY, Color.FromArgb(inactiveMarkerAlpha, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true, clip: p);
            DrawMarker(ctx, mEnd, markerTop, markerHeight, trackCY, Color.FromArgb(inactiveMarkerAlpha, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false, clip: p);
        }

        // Second pass: active marker(s) drawn last at full opacity so nothing bleeds through
        if (!isMultiSelect && selectedList.Count == 1)
        {
            var section = selectedList[0];
            var idx = sections.IndexOf(section);
            if (idx >= 0 && section.StartTime.HasValue && section.EndTime.HasValue)
            {
                var baseColor = section.SectionColor;
                var xStart = p.XFromTime(section.StartTime.Value);
                var xEnd = p.XFromTime(section.EndTime.Value);

                // Only the genuinely selected section is draggable. This list can instead be holding
                // a hover preview, and grabbing that would move whichever section really is
                // selected — a different one.
                if (IsSoleSelected(section))
                {
                    AddMarkerHit(xStart, activeMarkerTop, activeMarkerHeight, isStart: true, p);
                    AddMarkerHit(xEnd, activeMarkerTop, activeMarkerHeight, isStart: false, p);
                }

                DrawMarker(ctx, xStart, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true, widthOverride: 4.0, clip: p);
                DrawMarker(ctx, xEnd, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false, widthOverride: 4.0, clip: p);
            }
        }

        if (isMultiSelect && mergedSpan.HasValue)
        {
            var multiSelectFull = Color.FromArgb(255, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B);
            DrawMarker(ctx, p.XFromTime(mergedSpan.Value.Start), activeMarkerTop, activeMarkerHeight, trackCY, multiSelectFull, isStartMarker: true, widthOverride: 3.5, clip: p);
            DrawMarker(ctx, p.XFromTime(mergedSpan.Value.End), activeMarkerTop, activeMarkerHeight, trackCY, multiSelectFull, isStartMarker: false, widthOverride: 3.5, clip: p);

            if (hoveredSection != null && hoveredSection.StartTime.HasValue && hoveredSection.EndTime.HasValue
                && !IsEncapsulated(hoveredSection, mergedSpan))
            {
                var baseColor = hoveredSection.SectionColor;
                var xStart = p.XFromTime(hoveredSection.StartTime.Value);
                var xEnd = p.XFromTime(hoveredSection.EndTime.Value);
                DrawMarker(ctx, xStart, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true, widthOverride: 4.0, clip: p);
                DrawMarker(ctx, xEnd, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false, widthOverride: 4.0, clip: p);
            }
        }
    }

    /// <summary>
    /// Whether this section is the whole of the current selection, which is the condition the view
    /// requires before it will apply a boundary drag.
    /// </summary>
    private bool IsSoleSelected(LoopSection section)
    {
        if (SelectedLoopSections is not { } selected)
            return false;
        using var it = selected.GetEnumerator();
        return it.MoveNext() && ReferenceEquals(it.Current, section) && !it.MoveNext();
    }

    /// <summary>
    /// Records a grab rect for a draggable boundary, so it can be caught anywhere on the marker
    /// band rather than only on its time-label pill. Skipped when the marker is off the band.
    /// </summary>
    private void AddMarkerHit(double x, double top, double height, bool isStart, in TimelineProjection p)
    {
        if (!p.ContainsX(x))
            return;
        _markerHits.Add((new Rect(x - _markerGrabTolerance, top, _markerGrabTolerance * 2, height), isStart));
    }

    private void DrawGroupBrackets(DrawingContext ctx, in TimelineProjection p, double trackY, HashSet<LoopSection> selectedSet)
    {
        if (p.Span <= _viewEpsilon)
            return;
        var groups = LoopGroups?.ToList();
        if (groups == null || groups.Count == 0) return;

        var top = trackY + _trackHeight + _markerOverhang + _groupBracketGap;

        foreach (var group in groups)
        {
            var members = group.Sections.Where(s => s.StartTime.HasValue && s.EndTime.HasValue).ToList();
            if (members.Count == 0) continue;

            var minStart = members.Min(s => s.StartTime!.Value);
            var maxEnd = members.Max(s => s.EndTime!.Value);
            if (maxEnd <= minStart) continue;
            if (!p.Intersects(minStart, maxEnd))
                continue;

            var (xs, xe) = BarExtent(p, minStart, maxEnd);

            // Bracket is "active" when every section in the group is in the current selection.
            bool isActive = members.All(selectedSet.Contains);
            byte alpha = isActive ? (byte)230 : (byte)140;

            var baseColor = group.BaseColor;
            var fill = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));

            ctx.DrawRectangle(fill, null,
                new Rect(xs, top, xe - xs, _groupBracketHeight),
                _groupBracketHeight / 2, _groupBracketHeight / 2);
        }
    }

    /// <summary>
    /// The full-duration miniature below the track. The well keeps its place whether or not there
    /// is a window to show in it, so zooming fills a container already on screen rather than
    /// conjuring one.
    /// </summary>
    private void DrawOverviewStrip(DrawingContext ctx, List<LoopSection> sections, double dur)
    {
        var o = OverviewProjection;
        var well = new Rect(o.X, OverviewTop, o.Width, _overviewHeight);

        // At full zoom-out the strip has nothing to say that the track is not already saying, so it
        // waits as an empty outline rather than a slab of dead background.
        if (!IsZoomed)
        {
            DrawOverviewRim(ctx, well, _overviewEmptyRimColor);
            return;
        }

        ctx.DrawRectangle(new SolidColorBrush(_overviewWellColor), null, well,
            _overviewRadius, _overviewRadius);

        DrawOverviewContents(ctx, sections, o, well.Deflate(_overviewRimThickness));

        // Rim over the contents so they cannot ride over it, then the playhead over the rim so it
        // can overhang the well.
        DrawOverviewRim(ctx, well, _overviewRimColor);
        DrawOverviewPlayhead(ctx, o, dur, well);
    }

    /// <summary>Inset by half the stroke, so the rim stays hairline-crisp on the well's edge.</summary>
    private static void DrawOverviewRim(DrawingContext ctx, Rect well, Color color) =>
        ctx.DrawRectangle(null,
            new Pen(new SolidColorBrush(color), _overviewRimThickness),
            well.Deflate(_overviewRimThickness / 2),
            _overviewRadius, _overviewRadius);

    /// <summary>
    /// Everything positioned by time inside the overview well, clipped to its interior. Painted in
    /// the order the eye should rank them: sections, the scrim that demotes the ones outside the
    /// view window, then the window's own edges.
    /// </summary>
    private void DrawOverviewContents(DrawingContext ctx, List<LoopSection> sections,
        in TimelineProjection o, Rect interior)
    {
        if (interior.Width <= 0 || interior.Height <= 0)
            return;

        using var _ = ctx.PushClip(new RoundedRect(interior, _overviewRadius));

        for (int i = 0; i < sections.Count; i++)
        {
            if (!IsDrawable(sections[i], o))
                continue;
            DrawSectionFill(ctx, sections[i], o, interior.Y, interior.Height, alpha: _overviewSectionAlpha);
        }

        // The extent is clamped to the well, so a window flush against an end leaves no scrim on
        // that side and its edge line lands under the rim.
        var (wx0, wx1) = OverviewWindowExtent(o);
        var scrim = new SolidColorBrush(_overviewScrimColor);
        if (wx0 > interior.X)
            ctx.DrawRectangle(scrim, null, new Rect(interior.X, interior.Y, wx0 - interior.X, interior.Height));
        if (wx1 < interior.Right)
            ctx.DrawRectangle(scrim, null, new Rect(wx1, interior.Y, interior.Right - wx1, interior.Height));

        // Both edges turn inward, so the narrowest window the extent allows still shows some of
        // what is inside it.
        var edge = new SolidColorBrush(_overviewWindowEdgeColor);
        ctx.DrawRectangle(edge, null, new Rect(wx0, interior.Y, _overviewWindowEdgeWidth, interior.Height));
        ctx.DrawRectangle(edge, null,
            new Rect(wx1 - _overviewWindowEdgeWidth, interior.Y, _overviewWindowEdgeWidth, interior.Height));
    }

    /// <summary>
    /// The strip's playhead, drawn outside the well's clip so it can overhang top and bottom the way
    /// the track's does. Clipped sideways only, so a playhead at either end of the media cannot
    /// spill half its width past the well.
    /// </summary>
    private void DrawOverviewPlayhead(DrawingContext ctx, in TimelineProjection o, double dur, Rect well)
    {
        var headX = o.XFromSeconds(_displayFraction * dur);
        if (!o.ContainsX(headX))
            return;

        var top = well.Y - _overviewPlayheadOverhang;
        var height = well.Height + _overviewPlayheadOverhang * 2;

        using var _ = ctx.PushClip(new Rect(well.X, top, well.Width, height));
        DrawPlayheadBar(ctx, headX, top, height, _overviewPlayheadWidth);
    }

    /// <summary>
    /// Pixel extent of the visible window on the overview strip, widened inward when the zoom is
    /// deep enough that it would otherwise be too thin to grab.
    /// </summary>
    private (double X0, double X1) OverviewWindowExtent(in TimelineProjection o)
    {
        const double MinWindowWidth = 6.0;
        var x0 = o.ClampX(o.XFromSeconds(_viewStart));
        var x1 = o.ClampX(o.XFromSeconds(_viewStart + VisibleSpanSeconds));
        if (x1 - x0 >= MinWindowWidth)
            return (x0, x1);
        if (x0 + MinWindowWidth <= o.Right)
            return (x0, x0 + MinWindowWidth);
        return (Math.Max(o.X, o.Right - MinWindowWidth), o.Right);
    }

    private void DrawPlayhead(DrawingContext ctx, in TimelineProjection p, double trackY)
    {
        var headX = p.XFromSeconds(_displayFraction * Duration.TotalSeconds);
        if (!p.ContainsX(headX))
            return;
        DrawPlayheadBar(ctx, headX, trackY - _markerOverhang,
            _trackHeight + _markerOverhang * 2, _playheadWidth);
    }

    /// <summary>
    /// The playhead's own geometry, centred on <paramref name="x"/>. The track and the overview
    /// strip differ only in how much of the control they span.
    /// </summary>
    private static void DrawPlayheadBar(DrawingContext ctx, double x, double top, double height, double width)
    {
        var stroke = new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 0.5);
        ctx.DrawRectangle(new SolidColorBrush(Colors.White), stroke,
            new Rect(x - width / 2, top, width, height), 1.0, 1.0);
    }

    private void DrawTimeLabel(DrawingContext ctx, double dur, double w, double h, double tx, double tw)
    {
        if (dur <= 0 || w <= 80) return;
        var currentTs = TimeSpan.FromSeconds(Math.Clamp(_displayFraction * dur, 0, dur));
        var label = $"{FormatTime(currentTs)} / {FormatTime(Duration)}";
        var ft = new FormattedText(
            label,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI", weight: FontWeight.SemiBold),
            13,
            new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)));
        ctx.DrawText(ft, new Point(tx + tw - ft.Width - 8, (h - ft.Height) / 2));
    }

    private void DrawLoopTimingLabels(DrawingContext ctx,
        List<LoopSection> selectedList, (TimeSpan Start, TimeSpan End)? mergedSpan,
        in TimelineProjection p, double trackY)
    {
        if (selectedList.Count == 0 || p.Span <= _viewEpsilon)
            return;

        bool isMultiSelect = selectedList.Count > 1;
        TimeSpan? startTime, endTime;

        if (isMultiSelect)
        {
            startTime = mergedSpan?.Start;
            endTime   = mergedSpan?.End;
        }
        else
        {
            startTime = selectedList[0].StartTime;
            endTime   = selectedList[0].EndTime;
        }

        if (!startTime.HasValue && !endTime.HasValue) return;

        var labelBrush = new SolidColorBrush(IsLocked
            ? Color.FromArgb(140, 200, 200, 200)
            : isMultiSelect
                ? Color.FromArgb(220, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B)
                : Color.FromArgb(220, 255, 255, 255));
        var typeface = new Typeface("Segoe UI", weight: FontWeight.SemiBold);
        const double FontSize = 12;
        const double LabelPadH = 3;
        const double LabelPadV = 2;
        const double CornerR = 3;
        const double LabelGap = 4;

        var activeMarkerTop    = trackY - (_markerOverhang + 5.0);
        var activeMarkerBottom = trackY + _trackHeight + (_markerOverhang + 5.0);

        FormattedText? startFt = null, endFt = null;
        double xStartCenter = 0, xEndCenter = 0;

        // A label is skipped outright when its boundary is off the visible band: pinning it to the
        // track edge would misreport where the boundary is, and the pill is also its drag target.
        if (startTime.HasValue && p.ContainsX(p.XFromTime(startTime.Value)))
        {
            startFt = new FormattedText(
                FormatTimeLabel(startTime.Value),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, FontSize, labelBrush);
            xStartCenter = p.XFromTime(startTime.Value);
        }

        if (endTime.HasValue && p.ContainsX(p.XFromTime(endTime.Value)))
        {
            endFt = new FormattedText(
                FormatTimeLabel(endTime.Value),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, FontSize, labelBrush);
            xEndCenter = p.XFromTime(endTime.Value);
        }

        double defaultY = activeMarkerTop - (startFt?.Height ?? endFt?.Height ?? 0) - LabelGap;
        double startY = defaultY;
        double endY   = defaultY;

        // Stagger start label below if both are present and would overlap
        if (startFt != null && endFt != null)
        {
            double gap = xEndCenter - xStartCenter;
            if (gap < startFt.Width / 2 + endFt.Width / 2 + 10)
                startY = activeMarkerBottom + LabelGap;
        }

        var bgBrush = new SolidColorBrush(Color.FromArgb(140, 20, 20, 20));

        if (startFt != null)
        {
            double lx = Math.Clamp(xStartCenter - startFt.Width / 2, p.X, p.Right - startFt.Width);
            var bgRect = new Rect(lx - LabelPadH, startY - LabelPadV, startFt.Width + LabelPadH * 2, startFt.Height + LabelPadV * 2);
            ctx.DrawRectangle(bgBrush, null, bgRect, CornerR, CornerR);
            ctx.DrawText(startFt, new Point(lx, startY));
            _timeLabelHits.Add((bgRect, true));
        }

        if (endFt != null)
        {
            double lx = Math.Clamp(xEndCenter - endFt.Width / 2, p.X, p.Right - endFt.Width);
            var bgRect = new Rect(lx - LabelPadH, endY - LabelPadV, endFt.Width + LabelPadH * 2, endFt.Height + LabelPadV * 2);
            ctx.DrawRectangle(bgBrush, null, bgRect, CornerR, CornerR);
            ctx.DrawText(endFt, new Point(lx, endY));
            _timeLabelHits.Add((bgRect, false));
        }
    }

    private static string FormatTimeLabel(TimeSpan t)
    {
        var cs = t.Milliseconds / 10;
        if (t.TotalSeconds >= 60)
            return $"{(int)t.TotalMinutes}:{t.Seconds:D2}.{cs:D2}";
        return $"{t.Seconds}.{cs:D2}";
    }

    private void DrawGlow(DrawingContext ctx, double w, double trackY, Color color)
    {
        const double YExpand = 23.8;
        const double HFade = 0.06; // fraction of width to fade on each horizontal edge

        var peakA = (byte)(_glowIntensity * 120);
        var fade = Color.FromArgb(0, color.R, color.G, color.B);
        var peak = Color.FromArgb(peakA, color.R, color.G, color.B);
        var rect = new Rect(0, trackY - YExpand, w, _trackHeight + YExpand * 2);

        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(fade, 0.00),
                new GradientStop(peak, 0.38),
                new GradientStop(peak, 0.62),
                new GradientStop(fade, 1.00),
            }
        };

        var hMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Colors.Transparent, 0.0),
                new GradientStop(Colors.White,       HFade),
                new GradientStop(Colors.White,       1.0 - HFade),
                new GradientStop(Colors.Transparent, 1.0),
            }
        };

        using (ctx.PushOpacityMask(hMask, rect))
            ctx.DrawRectangle(brush, null, rect);
    }

    private static void DrawSectionFill(DrawingContext ctx, LoopSection section,
        in TimelineProjection p, double top, double height, byte alpha)
    {
        const double FillInset = 0.5;
        var baseColor = section.SectionColor;
        var (xStart, xEnd) = BarExtent(p, section.StartTime!.Value, section.EndTime!.Value);
        ctx.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
            null,
            new Rect(xStart + FillInset, top, Math.Max(0, xEnd - xStart - FillInset * 2), height));
    }

    private static void DrawMarker(DrawingContext ctx, double x, double top,
        double height, double trackCY, Color color, bool isStartMarker, double widthOverride = _markerWidth,
        TimelineProjection? clip = null)
    {
        const double TipDepth = 3.8;
        var halfW = widthOverride / 2;

        // Reject before building geometry: at high zoom most markers are off the band.
        if (clip is { } c && (x < c.X - halfW - TipDepth || x > c.Right + halfW + TipDepth))
            return;

        var brush = new SolidColorBrush(color);
        var bottom = top + height;

        var geometry = new StreamGeometry();
        using (var sgc = geometry.Open())
        {
            if (isStartMarker)
            {
                sgc.BeginFigure(new Point(x - halfW, top), isFilled: true);
                sgc.LineTo(new Point(x + halfW, top));
                sgc.LineTo(new Point(x + halfW + TipDepth, trackCY));
                sgc.LineTo(new Point(x + halfW, bottom));
                sgc.LineTo(new Point(x - halfW, bottom));
                sgc.EndFigure(isClosed: true);
            }
            else
            {
                sgc.BeginFigure(new Point(x + halfW, top), isFilled: true);
                sgc.LineTo(new Point(x - halfW, top));
                sgc.LineTo(new Point(x - halfW - TipDepth, trackCY));
                sgc.LineTo(new Point(x - halfW, bottom));
                sgc.LineTo(new Point(x + halfW, bottom));
                sgc.EndFigure(isClosed: true);
            }
        }
        var stroke = new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 0.5);
        ctx.DrawGeometry(brush, stroke, geometry);
    }

    private static string FormatTime(TimeSpan t) =>
        t.Hours > 0 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    /// <summary>
    /// Maps media time to pixels for one horizontal band of the control. The track and the overview
    /// strip render the same sections through two different instances, which is why the draw helpers
    /// take a projection rather than reading viewport state off the control.
    /// </summary>
    private readonly record struct TimelineProjection(double X, double Width, double Start, double Span)
    {
        public double Right => X + Width;
        public double End => Start + Span;

        public double XFromSeconds(double seconds) => X + (seconds - Start) / Span * Width;
        public double XFromTime(TimeSpan t) => XFromSeconds(t.TotalSeconds);
        public double SecondsFromX(double x) => Start + (x - X) / Width * Span;
        public TimeSpan TimeFromX(double x) => TimeSpan.FromSeconds(SecondsFromX(x));
        public double ClampX(double x) => Math.Clamp(x, X, Right);
        public bool ContainsX(double x) => x >= X && x <= Right;
        public bool Intersects(TimeSpan start, TimeSpan end) =>
            end.TotalSeconds >= Start && start.TotalSeconds <= End;
    }

    /// <summary>
    /// Pixel extent of a time span, clamped to the visible band. Spans that survive culling but land
    /// sub-pixel are widened inward so they stay visible without escaping the band.
    /// </summary>
    private static (double X0, double X1) BarExtent(in TimelineProjection p, TimeSpan start, TimeSpan end)
    {
        var x0 = p.ClampX(p.XFromTime(start));
        var x1 = p.ClampX(p.XFromTime(end));
        if (x1 - x0 >= _minBarWidth)
            return (x0, x1);
        if (x0 + _minBarWidth <= p.Right)
            return (x0, x0 + _minBarWidth);
        return (Math.Max(p.X, p.Right - _minBarWidth), p.Right);
    }

    private double PositionToFraction(double x)
    {
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return 0;

        // Clamp inside the viewport before converting: a scrub dragged past the track edge should
        // stop at the edge of what is on screen, not jump to whatever lies off it.
        var p = TrackProjection;
        return Math.Clamp(Math.Clamp(p.SecondsFromX(x), p.Start, p.End) / dur, 0, 1);
    }

    private TimeSpan XToTime(double x) =>
        TimeSpan.FromSeconds(PositionToFraction(x) * Duration.TotalSeconds);

    private void UpdateScrubPosition(double x)
    {
        _displayFraction = PositionToFraction(x);
        _previewFraction = _displayFraction;
        NotifyPreviewedSections();
        ResetPreviewClearTimer();
        InvalidateVisual();
    }

    // --- Pointer events ---

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pos = e.GetPosition(this);

        // Nudging a boundary keeps the wheel while the pointer is over its label.
        var delta = e.Delta.Y > 0 ? 0.05 : -0.05;
        foreach (var (hitRect, isStart) in _timeLabelHits)
        {
            if (!hitRect.Contains(pos)) continue;
            if (isStart) StartTimeWheelRequested?.Invoke(this, delta);
            else         EndTimeWheelRequested?.Invoke(this, delta);
            e.Handled = true;
            return;
        }

        if (e.Delta.Y == 0 || Duration.TotalSeconds <= 0)
            return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            if (!IsZoomed)
                return;
            PanByPixels(e.Delta.Y * TrackWidth * _wheelPanFraction);
        }
        else
        {
            // Continuous rather than per-notch, so precision trackpads zoom smoothly.
            ZoomAt(pos.X, Math.Pow(_zoomStep, -Math.Clamp(e.Delta.Y, -3, 3)));
        }

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (_isDraggingOverview)
        {
            UpdateOverviewDrag(e.GetPosition(this).X);
            return;
        }

        if (_isPanning)
        {
            var px = e.GetPosition(this).X;
            PanByPixels(px - _panLastX);
            _panLastX = px;
            return;
        }

        if (_isDraggingMarker)
        {
            var time = XToTime(e.GetPosition(this).X);
            if (_isDraggingStartMarker) StartTimeDragMoved?.Invoke(this, time);
            else                        EndTimeDragMoved?.Invoke(this, time);
            return;
        }

        var x = e.GetPosition(this).X;
        if (_isScrubbing)
        {
            UpdateScrubPosition(x);
            return;
        }

        var fraction = PositionToFraction(x);
        var dur = Duration.TotalSeconds;
        // Over the padding there is no time under the cursor; without this the hover would preview
        // whatever sits at the window edge.
        if (dur > 0 && TrackProjection.ContainsX(x))
        {
            var hoverTime = TimeSpan.FromSeconds(fraction * dur);
            bool overSection = LoopSections?.Any(s =>
                s.StartTime.HasValue && s.EndTime.HasValue &&
                hoverTime >= s.StartTime.Value &&
                hoverTime <= s.EndTime.Value) ?? false;
            _previewFraction = overSection ? fraction : null;
        }
        else
        {
            _previewFraction = null;
        }
        NotifyPreviewedSections();
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (IsGestureActive)
            return;
        _previewClearTimer?.Stop();
        _previewFraction = null;
        NotifyPreviewedSections();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        var pos = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;

        // Checked ahead of the left-button gate below, which returns on any other button.
        if (props.IsMiddleButtonPressed)
        {
            if (!IsZoomed)
                return;
            _isPanning = true;
            _panLastX = pos.X;
            _followSuspended = true;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
            return;

        // The strip owns its whole band, painted or not: that gives the bar a few pixels of grab
        // margin above and below, and keeps the reserved space from scrubbing the playhead.
        if (pos.Y >= OverviewBandTop)
        {
            if (!IsZoomed)
                return;
            BeginOverviewDrag(pos.X);
            e.Pointer.Capture(this);
            return;
        }

        if (!IsLocked && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            foreach (var (hitRect, isStart) in _timeLabelHits)
            {
                if (hitRect.Contains(pos))
                {
                    _isDraggingMarker = true;
                    _isDraggingStartMarker = isStart;
                    e.Pointer.Capture(this);
                    return;
                }
            }

            foreach (var (hitRect, isStart) in _markerHits)
            {
                if (hitRect.Contains(pos))
                {
                    _isDraggingMarker = true;
                    _isDraggingStartMarker = isStart;
                    e.Pointer.Capture(this);
                    return;
                }
            }
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            for (int i = _sectionBodyHits.Count - 1; i >= 0; i--)
            {
                if (_sectionBodyHits[i].Bounds.Contains(pos))
                {
                    LoopSectionClicked?.Invoke(this, _sectionBodyHits[i].Section);
                    return;
                }
            }
        }

        _isScrubbing = true;
        UpdateScrubPosition(pos.X);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        // Releasing capture raises PointerCaptureLost synchronously, so each gesture is torn down
        // before its Capture(null) call.
        if (_isPanning || _isDraggingOverview)
        {
            _isPanning = false;
            _isDraggingOverview = false;
            e.Pointer.Capture(null);
            return;
        }

        if (_isDraggingMarker)
        {
            _isDraggingMarker = false;
            e.Pointer.Capture(null);
            MarkerDragCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!_isScrubbing)
            return;

        var time = XToTime(e.GetPosition(this).X);
        _isScrubbing = false;
        var dur = Duration.TotalSeconds;
        _displayFraction = dur > 0 ? time.TotalSeconds / dur : 0;
        // A deliberate seek is the user saying where they want to be, so following resumes.
        _followSuspended = false;
        e.Pointer.Capture(null);
        SeekRequested?.Invoke(this, time);
        ResetPreviewClearTimer();
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        // A normal release resolves in OnPointerReleased; this only catches capture being taken
        // away mid-gesture, which abandons it without seeking.
        if (!IsGestureActive)
            return;

        bool wasDraggingMarker = _isDraggingMarker;
        _isScrubbing = false;
        _isDraggingMarker = false;
        _isPanning = false;
        _isDraggingOverview = false;

        var dur = Duration.TotalSeconds;
        _displayFraction = dur > 0 ? Math.Clamp(CurrentTime.TotalSeconds / dur, 0, 1) : 0;
        _previewFraction = null;
        NotifyPreviewedSections();

        // The drag has already written the new time onto the section, so it still needs saving.
        if (wasDraggingMarker)
            MarkerDragCompleted?.Invoke(this, EventArgs.Empty);

        InvalidateVisual();
    }
}
