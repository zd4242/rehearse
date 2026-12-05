using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rehearse.Features.Shared.MediaControls.Timeline;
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

    public static readonly StyledProperty<bool> LoopingActiveProperty =
        AvaloniaProperty.Register<VideoTimelineControl, bool>(nameof(LoopingActive));

    public static readonly StyledProperty<bool> IsAudioPreviewingBoundaryProperty =
        AvaloniaProperty.Register<VideoTimelineControl, bool>(nameof(IsAudioPreviewingBoundary));

    public static readonly StyledProperty<TimeSpan?> AudioPreviewWindowStartProperty =
        AvaloniaProperty.Register<VideoTimelineControl, TimeSpan?>(nameof(AudioPreviewWindowStart));

    public static readonly StyledProperty<TimeSpan?> AudioPreviewWindowEndProperty =
        AvaloniaProperty.Register<VideoTimelineControl, TimeSpan?>(nameof(AudioPreviewWindowEnd));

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

    public bool LoopingActive
    {
        get => GetValue(LoopingActiveProperty);
        set => SetValue(LoopingActiveProperty, value);
    }

    public bool IsAudioPreviewingBoundary
    {
        get => GetValue(IsAudioPreviewingBoundaryProperty);
        set => SetValue(IsAudioPreviewingBoundaryProperty, value);
    }

    public TimeSpan? AudioPreviewWindowStart
    {
        get => GetValue(AudioPreviewWindowStartProperty);
        set => SetValue(AudioPreviewWindowStartProperty, value);
    }

    public TimeSpan? AudioPreviewWindowEnd
    {
        get => GetValue(AudioPreviewWindowEndProperty);
        set => SetValue(AudioPreviewWindowEndProperty, value);
    }

    // --- Events ---
    public event EventHandler<TimeSpan>? SeekRequested;
    public event EventHandler<LoopSection>? LoopSectionClicked;
    public event EventHandler<LoopSection>? SectionDoubleClicked;
    public event EventHandler<IReadOnlyList<LoopSection>?>? PreviewedSectionsChanged;
    public event EventHandler<double>? StartTimeWheelRequested;
    public event EventHandler<double>? EndTimeWheelRequested;
    public event EventHandler<(TimeSpan Start, TimeSpan End, BoundaryEdge ActiveEdge)>? LoopRangeDragMoved;
    public event EventHandler? MarkerDragCompleted;
    public event EventHandler<TimelineHoverPreviewState?>? HoverPreviewChanged;
    public event EventHandler<TimelineZoomState>? ZoomStateChanged;
    public event EventHandler<TimeSpan>? DisplayTimeChanged;

    // --- Layout constants ---
    private const double _trackPadX = 12.0;
    private const double _groupBracketGap = 8.0;
    private const double _groupBracketHeight = 5.5;
    private const double _groupBracketRowGap = 3.5;

    private const double _overviewHeight = 12.0;
    private const double _overviewGap = 6.0;
    private const double _overviewBottomGap = 3.0;
    private const double _overviewBandMaxHeight = _overviewGap + _overviewHeight + _overviewBottomGap;
    private const double _overviewRimThickness = 1.0;
    private const double _overviewRadius = 2.0;
    private const double _overviewWindowEdgeWidth = 1.5;
    private const double _overviewPlayheadWidth = 2.5;
    private const double _overviewPlayheadOverhang = 3.0;

    private const double _minBarWidth = 4.5;
    private const double _viewEpsilon = 1e-6;
    private const double _handleGrabTolerance = 7.5;
    private const double _snapTolerancePx = 6.0;
    private const double _precisionDragScale = 0.2;

    private const double _minVisibleSeconds = 0.5;
    private const double _zoomStep = 1.25;
    private const double _followLeadFraction = 0.1;
    private const double _wheelPanFraction = 0.15;
    private const double _zoomToLoopPadFraction = 0.15;
    private const double _zoomToLoopMinPadSeconds = 0.5;
    private const double _framedEpsilon = 1e-3;

    private const double _normalWheelStepSec = 0.05;
    private const double _fineWheelStepSec = 0.01;
    private const double _coarseWheelStepSec = 0.25;

    private const double _renderTimerIntervalMs = 16.0;

    // --- Colors ---
    private static readonly Color _trackBaseColor = Color.FromRgb(0x2D, 0x29, 0x26);
    private static readonly Color _trackHoverBaseColor = Color.FromRgb(0x37, 0x32, 0x2F);
    private static readonly Color _trackRimColor = Color.FromRgb(0x4A, 0x44, 0x40);
    private static readonly Color _playedFillColor = Color.FromArgb(105, 224, 214, 204);
    private static readonly Color _sectionOutlineColor = Color.FromArgb(115, 16, 14, 12);
    private static readonly Color _sectionTopHighlightColor = Color.FromArgb(52, 255, 255, 255);
    private static readonly Color _multiSelectColor = Color.FromArgb(255, 64, 196, 255);
    private static readonly Color _normalGlowColor = Colors.White;
    private static readonly Color _downbeatGlowColor = Color.FromRgb(0xE8, 0xA8, 0x56);
    private static readonly Color _loopInactiveScrimColor = Color.FromArgb(62, 16, 14, 13);
    private static readonly Color _audioPreviewFillColor = Color.FromArgb(95, 232, 168, 86);
    private static readonly Color _audioPreviewEdgeColor = Color.FromArgb(230, 255, 224, 178);

    private static readonly Color _overviewWellColor = Color.FromRgb(0x1D, 0x1A, 0x18);
    private static readonly Color _overviewRimColor = Color.FromRgb(0x48, 0x43, 0x40);
    private static readonly Color _overviewScrimColor = Color.FromArgb(145, 0x1D, 0x1A, 0x18);
    private static readonly Color _overviewWindowEdgeColor = Color.FromArgb(235, 255, 255, 255);

    private static readonly Cursor _handCursor = new(StandardCursorType.Hand);
    private static readonly Cursor _resizeCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor _panCursor = new(StandardCursorType.SizeAll);

    // --- State ---
    private readonly TimelineAnimationState _anim = new();
    private bool _isScrubbing;
    private double _displayFraction;
    private bool _isPointerInside;
    private double? _hoverX;
    private Point _lastPointerPos;
    private LoopSection? _hoveredSection;

    private List<TimelineSectionPlacement> _lastPlacements = [];
    private Dictionary<LoopSection, int>? _lastLaneMap;
    private LoopSection? _lastModifiedSection;
    private readonly List<(Rect Bounds, bool IsStart)> _handleHits = [];
    private bool _isDraggingMarker;
    private bool _isDraggingStartMarker;
    private double _markerDragSeconds;
    private double _markerDragPivotSeconds;
    private double _markerDragLastX;

    // --- Viewport state ---
    private double _viewStart;
    private double _viewSpan;
    private bool _followSuspended;
    private bool _isPanning;
    private double _panLastX;
    private bool _isDraggingOverview;
    private double _overviewGrabOffset;
    private bool _lastReportedZoomed;
    private double _lastReportedZoomFactor = 1.0;

    // --- Collection subscriptions ---
    private INotifyCollectionChanged? _sectionsCollection;
    private INotifyCollectionChanged? _selectedCollection;
    private INotifyCollectionChanged? _groupsCollection;
    private readonly List<(LoopSection Section, PropertyChangedEventHandler Handler)> _sectionSubs = [];
    private readonly Dictionary<LoopSectionGroup, (PropertyChangedEventHandler Prop, NotifyCollectionChangedEventHandler Sections)> _groupSubs = new();

    // --- Unified 60fps render & interpolation loop ---
    private DispatcherTimer? _renderTimer;
    private readonly Stopwatch _frameStopwatch = new();
    private readonly Stopwatch _interpStopwatch = new();
    private TimeSpan _interpBaselineTime;
    private int _lastReportedWholeSecond = -1;

    // --- Computed layout ---
    private double TrackWidth => Math.Max(1.0, Bounds.Width - _trackPadX * 2);

    private TimelineProjection TrackProjection =>
        new(_trackPadX, TrackWidth, _viewStart, VisibleSpanSeconds);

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

    private double OverviewCurrentBandHeight => _overviewBandMaxHeight * _anim.OverviewRevealT;
    private double OverviewBandTop => Bounds.Height - OverviewCurrentBandHeight;
    private double OverviewTop => OverviewBandTop + _overviewGap;

    static VideoTimelineControl()
    {
        AffectsRender<VideoTimelineControl>(
            CurrentTimeProperty, DurationProperty,
            LoopSectionsProperty, SelectedLoopSectionsProperty,
            LoopGroupsProperty,
            ExternalPreviewedLoopSectionsProperty,
            IsLockedProperty,
            LoopingActiveProperty,
            IsAudioPreviewingBoundaryProperty,
            AudioPreviewWindowStartProperty,
            AudioPreviewWindowEndProperty);

        FocusableProperty.OverrideDefaultValue<VideoTimelineControl>(false);
        ClipToBoundsProperty.OverrideDefaultValue<VideoTimelineControl>(false);
        CursorProperty.OverrideDefaultValue<VideoTimelineControl>(_handCursor);
    }

    public VideoTimelineControl()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (!IsEffectivelyVisible)
        {
            _renderTimer?.Stop();
            ClearHoverState();
            return;
        }

        if (IsPlaying)
        {
            var dur = Duration.TotalSeconds;
            _displayFraction = dur > 0 ? Math.Clamp(CurrentTime.TotalSeconds / dur, 0, 1) : 0;
            _interpBaselineTime = CurrentTime;
            _interpStopwatch.Restart();
            EnsureRenderTimerRunning();
        }
        else if (_anim.NeedsTick())
        {
            EnsureRenderTimerRunning();
        }

        InvalidateVisual();
    }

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
            UpdateZoomTargetsAndNotify();
            return;
        }

        (start, span) = ClampViewport(start, span);
        if (Math.Abs(start - _viewStart) < _viewEpsilon && Math.Abs(span - _viewSpan) < _viewEpsilon)
            return;

        _viewStart = start;
        _viewSpan = span;
        UpdateZoomTargetsAndNotify();
        InvalidateVisual();
    }

    public void ResetViewport()
    {
        _followSuspended = false;
        SetViewport(0, Duration.TotalSeconds);
    }

    private void UpdateZoomTargetsAndNotify()
    {
        var zoomed = IsZoomed;
        _anim.OverviewRevealTarget = zoomed ? 1.0 : 0.0;
        EnsureRenderTimerRunning();

        var factor = zoomed && VisibleSpanSeconds > _viewEpsilon
            ? Duration.TotalSeconds / VisibleSpanSeconds
            : 1.0;

        if (zoomed != _lastReportedZoomed || Math.Abs(factor - _lastReportedZoomFactor) >= 0.05)
        {
            _lastReportedZoomed = zoomed;
            _lastReportedZoomFactor = factor;
            ZoomStateChanged?.Invoke(this, new TimelineZoomState(zoomed, factor));
        }
    }

    private void UpdateFollow()
    {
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
            if (inView)
                _followSuspended = false;

            return;
        }

        if (inView)
            return;

        SetViewport(head - span * _followLeadFraction, span);
    }

    private void ZoomAt(double pointerX, double factor)
    {
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return;

        var p = TrackProjection;
        var newSpan = ClampViewport(_viewStart, p.Span * factor).Span;
        if (Math.Abs(newSpan - p.Span) < _viewEpsilon)
            return;

        var anchorSeconds = Math.Clamp(p.SecondsFromX(pointerX), 0, dur);
        var anchorFraction = Math.Clamp((pointerX - p.X) / p.Width, 0, 1);

        _followSuspended = true;
        SetViewport(anchorSeconds - anchorFraction * newSpan, newSpan);
    }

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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if ((change.Property == CurrentTimeProperty || change.Property == DurationProperty) && !_isScrubbing)
        {
            var dur = Duration.TotalSeconds;
            _displayFraction = dur > 0 ? Math.Clamp(CurrentTime.TotalSeconds / dur, 0, 1) : 0;

            if (change.Property == CurrentTimeProperty)
            {
                _interpBaselineTime = CurrentTime;
                _interpStopwatch.Restart();
                UpdateFollow();
                EmitDisplayTime(force: false);
            }
            else
            {
                _isPanning = false;
                _isDraggingOverview = false;
                _viewStart = 0;
                _viewSpan = 0;
                _followSuspended = false;
                _anim.SnapOverviewReveal(false);
                UpdateZoomTargetsAndNotify();
                EmitDisplayTime(force: true);
            }
        }
        else if (change.Property == IsPlayingProperty)
        {
            if (IsPlaying)
            {
                _interpBaselineTime = CurrentTime;
                _interpStopwatch.Restart();
                EnsureRenderTimerRunning();
            }
            else
            {
                _interpStopwatch.Reset();
                var dur = Duration.TotalSeconds;
                _displayFraction = dur > 0 ? Math.Clamp(CurrentTime.TotalSeconds / dur, 0, 1) : 0;
                UpdateFollow();
                EmitDisplayTime(force: true);
                InvalidateVisual();
            }
        }
        else if (change.Property == PlaybackRateProperty)
        {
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
                _selectedCollection.CollectionChanged -= OnSelectedCollectionChanged;

            _selectedCollection = change.NewValue as INotifyCollectionChanged;
            if (_selectedCollection != null)
                _selectedCollection.CollectionChanged += OnSelectedCollectionChanged;

            InvalidateVisual();
        }
        else if (change.Property == ExternalPreviewedLoopSectionsProperty)
        {
            SyncHoveredSectionAnimationTargets();
        }
        else if (change.Property == TickFiredCountProperty)
        {
            _anim.TriggerGlow(IsLastTickFired);
            EnsureRenderTimerRunning();
            InvalidateVisual();
        }
        else if (change.Property == IsEnabledProperty && !IsEnabled)
        {
            ClearHoverState();
        }
    }

    // --- Unified 60fps render timer ---

    private void EnsureRenderTimerRunning()
    {
        if (!IsEffectivelyVisible)
            return;

        if (!IsPlaying && !_anim.NeedsTick())
            return;

        if (_renderTimer == null)
        {
            _renderTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(_renderTimerIntervalMs)
            };
            _renderTimer.Tick += OnRenderTimerTick;
        }

        if (!_renderTimer.IsEnabled)
        {
            _frameStopwatch.Restart();
            _renderTimer.Start();
        }
    }

    private void OnRenderTimerTick(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible)
        {
            _renderTimer?.Stop();
            return;
        }

        var dt = _frameStopwatch.Elapsed.TotalSeconds;
        _frameStopwatch.Restart();

        bool animActive = _anim.Tick(dt);
        bool interpActive = false;

        if (IsPlaying && !IsGestureActive)
        {
            var dur = Duration.TotalSeconds;
            if (dur > 0)
            {
                var elapsedSec = _interpStopwatch.Elapsed.TotalSeconds * PlaybackRate;
                var predicted = Math.Clamp(_interpBaselineTime.TotalSeconds + elapsedSec, 0, dur);
                _displayFraction = predicted / dur;
                UpdateFollow();
                EmitDisplayTime(force: false);
                interpActive = true;
            }
        }

        InvalidateVisual();

        if (!animActive && !interpActive && !IsPlaying)
            _renderTimer?.Stop();
    }

    private void EmitDisplayTime(bool force)
    {
        var dur = Duration.TotalSeconds;
        var ts = dur > 0 ? TimeSpan.FromSeconds(Math.Clamp(_displayFraction * dur, 0, dur)) : TimeSpan.Zero;
        var wholeSec = (int)Math.Floor(ts.TotalSeconds);
        if (force || wholeSec != _lastReportedWholeSecond)
        {
            _lastReportedWholeSecond = wholeSec;
            DisplayTimeChanged?.Invoke(this, ts);
        }
    }

    // --- Collection subscription management ---

    private void AttachSectionsCollection(IEnumerable<LoopSection>? sections)
    {
        if (_sectionsCollection != null)
            _sectionsCollection.CollectionChanged += OnSectionsCollectionChanged;

        if (sections != null)
        {
            foreach (var s in sections)
                SubscribeSection(s);
        }
    }

    private void DetachSectionsCollection()
    {
        if (_sectionsCollection != null)
            _sectionsCollection.CollectionChanged -= OnSectionsCollectionChanged;

        foreach (var (section, handler) in _sectionSubs)
            section.PropertyChanged -= handler;

        _sectionSubs.Clear();
        _lastLaneMap = null;
        _lastModifiedSection = null;
    }

    private void SubscribeSection(LoopSection section)
    {
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName is nameof(LoopSection.StartTime) or nameof(LoopSection.EndTime))
                _lastModifiedSection = section;

            InvalidateVisual();
        };
        section.PropertyChanged += handler;
        _sectionSubs.Add((section, handler));
    }

    private void UnsubscribeSection(LoopSection section)
    {
        var idx = _sectionSubs.FindIndex(x => ReferenceEquals(x.Section, section));
        if (idx < 0)
            return;

        section.PropertyChanged -= _sectionSubs[idx].Handler;
        _sectionSubs.RemoveAt(idx);
    }

    private void OnSectionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (LoopSection s in e.OldItems)
                UnsubscribeSection(s);
        }

        if (e.NewItems != null)
        {
            foreach (LoopSection s in e.NewItems)
                SubscribeSection(s);
        }

        InvalidateVisual();
    }

    private void AttachGroupsCollection(IEnumerable<LoopSectionGroup>? groups)
    {
        if (_groupsCollection != null)
            _groupsCollection.CollectionChanged += OnGroupsCollectionChanged;

        if (groups != null)
        {
            foreach (var g in groups)
                SubscribeGroup(g);
        }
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
        if (_groupSubs.ContainsKey(g))
            return;

        PropertyChangedEventHandler prop = (_, _) => InvalidateVisual();
        NotifyCollectionChangedEventHandler secs = (_, _) => InvalidateVisual();
        g.PropertyChanged += prop;
        g.Sections.CollectionChanged += secs;
        _groupSubs[g] = (prop, secs);
    }

    private void UnsubscribeGroup(LoopSectionGroup g)
    {
        if (!_groupSubs.TryGetValue(g, out var handlers))
            return;

        g.PropertyChanged -= handlers.Prop;
        g.Sections.CollectionChanged -= handlers.Sections;
        _groupSubs.Remove(g);
    }

    private void OnGroupsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (LoopSectionGroup g in e.OldItems)
                UnsubscribeGroup(g);
        }

        if (e.NewItems != null)
        {
            foreach (LoopSectionGroup g in e.NewItems)
                SubscribeGroup(g);
        }

        InvalidateVisual();
    }

    private void OnSelectedCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        DetachSectionsCollection();
        _sectionsCollection = LoopSections as INotifyCollectionChanged;
        AttachSectionsCollection(LoopSections);

        DetachGroupsCollection();
        _groupsCollection = LoopGroups as INotifyCollectionChanged;
        AttachGroupsCollection(LoopGroups);

        if (_selectedCollection != null)
        {
            _selectedCollection.CollectionChanged -= OnSelectedCollectionChanged;
            _selectedCollection.CollectionChanged += OnSelectedCollectionChanged;
        }

        if (IsPlaying)
        {
            _interpBaselineTime = CurrentTime;
            _interpStopwatch.Restart();
            EnsureRenderTimerRunning();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachSectionsCollection();
        DetachGroupsCollection();
        if (_selectedCollection != null)
            _selectedCollection.CollectionChanged -= OnSelectedCollectionChanged;

        _renderTimer?.Stop();
        ClearHoverState();
    }

    // --- Rendering ---

    public override void Render(DrawingContext ctx)
    {
        _handleHits.Clear();

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0)
            return;

        var dur = Duration.TotalSeconds;
        var p = TrackProjection;
        var overviewBandH = OverviewCurrentBandHeight;
        var trackAreaH = Math.Max(24.0, h - overviewBandH);
        var groups = LoopGroups?.ToList() ?? [];
        var (groupPlacements, groupRowCount) = TimelineSectionLayout.AssignGroupRows(groups);
        var groupReserve = groupRowCount > 0
            ? _groupBracketGap + groupRowCount * _groupBracketHeight + (groupRowCount - 1) * _groupBracketRowGap
            : 0.0;
        var trackCenterY = Math.Max(14.0, (trackAreaH - groupReserve) / 2.0);

        var sections = LoopSections?.ToList() ?? [];
        var selectedList = (SelectedLoopSections ?? [])
            .Where(s => s.StartTime.HasValue && s.EndTime.HasValue)
            .ToList();
        var selectedSet = selectedList.ToHashSet();
        var mergedSpan = ComputeMergedSpan(selectedList);

        var activeSection = _isDraggingMarker ? GetSoleSelectedSection() : _lastModifiedSection;
        var (laneMap, laneCount) = TimelineSectionLayout.AssignLanes(sections, _lastLaneMap, activeSection);
        _lastLaneMap = laneMap;
        var metrics = TimelineSectionLayout.ComputeTrackMetrics(laneCount, trackCenterY, _anim.TrackHoverT);
        _lastPlacements = TimelineSectionLayout.ComputePlacements(sections, laneMap, metrics, p, _minBarWidth);

        if (_anim.GlowIntensity > 0)
            DrawGlow(ctx, w, metrics.TrackTop, metrics.TrackHeight);

        // Full-band transparent hit-test target so pointer hover stays continuous above/below thin resting tracks.
        ctx.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        var trackCornerR = Math.Min(metrics.TrackHeight / 2.0, 6.0);
        var trackRect = new Rect(p.X, metrics.TrackTop, p.Width, metrics.TrackHeight);
        var baseTrackColor = LerpColor(_trackBaseColor, _trackHoverBaseColor, _anim.TrackHoverT);

        // Recessed track well with subtle rim for high contrast against vivid loop sections
        ctx.DrawRectangle(
            new SolidColorBrush(baseTrackColor),
            new Pen(new SolidColorBrush(_trackRimColor), 1.0),
            trackRect.Deflate(0.5),
            trackCornerR,
            trackCornerR);

        using (ctx.PushClip(new Rect(p.X - 8.0, 0, p.Width + 16.0, trackAreaH)))
        {
            // Played progress on the base track (visible cleanly in gaps outside loop sections)
            var playedX = dur > 0 ? p.ClampX(p.XFromSeconds(_displayFraction * dur)) : p.X;
            if (playedX > p.X && dur > 0)
            {
                using (ctx.PushClip(new RoundedRect(trackRect, trackCornerR)))
                {
                    ctx.DrawRectangle(
                        new SolidColorBrush(_playedFillColor),
                        null,
                        new Rect(p.X, metrics.TrackTop, playedX - p.X, metrics.TrackHeight));
                }
            }

            // Clip section bodies & hover sweep strictly to the track column
            using (ctx.PushClip(new Rect(p.X, 0, p.Width, trackAreaH)))
            {
                DrawSections(ctx, _lastPlacements, selectedList, selectedSet, mergedSpan, metrics, p, playedX, dur);
                DrawHoverSeekPreview(ctx, metrics, p, playedX, dur);
                DrawLoopingActiveOverlay(ctx, selectedList, mergedSpan, metrics, p);
                DrawAudioPreviewHighlight(ctx, metrics, p);
                DrawGroupBrackets(ctx, p, metrics.TrackTop + metrics.TrackHeight, groupPlacements, selectedSet);
            }

            // Handles and playhead may overhang slightly at track edges (0 / Duration)
            DrawTrimHandles(ctx, selectedList, mergedSpan, metrics, p);
            DrawPlayhead(ctx, metrics, p, dur);
        }

        if (_anim.OverviewRevealT > 0.01 && dur > 0)
            DrawOverviewStrip(ctx, sections, dur);
    }

    private void DrawSections(
        DrawingContext ctx,
        List<TimelineSectionPlacement> placements,
        List<LoopSection> selectedList,
        HashSet<LoopSection> selectedSet,
        (TimeSpan Start, TimeSpan End)? mergedSpan,
        TimelineTrackMetrics metrics,
        in TimelineProjection p,
        double playedX,
        double dur)
    {
        bool isMultiSelect = selectedList.Count > 1;
        bool anySelected = selectedList.Count > 0;
        var popMax = TimelineSectionLayout.HoverPopAmount(metrics.LaneCount);
        var segRadius = metrics.LaneCount == 1 ? Math.Min(metrics.LaneHeight / 2.0, 4.5) : 2.5;

        // First pass: non-selected, non-hovered sections
        for (int i = 0; i < placements.Count; i++)
        {
            var pl = placements[i];
            var hoverT = _anim.GetSectionHoverT(pl.Section);
            var isSelected = selectedSet.Contains(pl.Section);
            if (isSelected || hoverT > 0.01)
                continue;

            byte alpha = anySelected ? (byte)215 : (byte)235;
            DrawSectionSegment(ctx, pl, alpha, popPx: 0, segRadius, playedX, dur, isEmphasized: false, showBrightBorder: false, liftColor: 0.0);
        }

        // Second pass: hovered sections (drawn above resting neighbors so hover pop is unobstructed)
        for (int i = 0; i < placements.Count; i++)
        {
            var pl = placements[i];
            var hoverT = _anim.GetSectionHoverT(pl.Section);
            var isSelected = selectedSet.Contains(pl.Section);
            if (isSelected || hoverT <= 0.01)
                continue;

            byte baseAlpha = anySelected ? (byte)215 : (byte)235;
            byte alpha = (byte)Math.Round(Lerp(baseAlpha, 255, hoverT));
            DrawSectionSegment(ctx, pl, alpha, popPx: popMax * hoverT, segRadius, playedX, dur, isEmphasized: false, showBrightBorder: hoverT > 0.2, liftColor: 0.1 * hoverT);
        }

        // Third pass: selected section(s)
        if (isMultiSelect && mergedSpan.HasValue)
        {
            for (int i = 0; i < placements.Count; i++)
            {
                var pl = placements[i];
                if (!selectedSet.Contains(pl.Section))
                    continue;

                DrawSectionSegment(ctx, pl, alpha: 235, popPx: 0.5, segRadius, playedX, dur, isEmphasized: false, showBrightBorder: false, liftColor: 0.05);
            }

            if (p.Intersects(mergedSpan.Value.Start, mergedSpan.Value.End))
            {
                var (xMs, xMe) = p.BarExtent(mergedSpan.Value.Start, mergedSpan.Value.End, _minBarWidth);
                var spanRect = new Rect(xMs, metrics.TrackTop - 1.5, Math.Max(0, xMe - xMs), metrics.TrackHeight + 3.0);
                ctx.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb(48, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B)),
                    new Pen(new SolidColorBrush(Color.FromArgb(235, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B)), 1.5),
                    spanRect, 3.5, 3.5);
            }
        }
        else if (selectedList.Count == 1)
        {
            var selected = selectedList[0];
            for (int i = 0; i < placements.Count; i++)
            {
                var pl = placements[i];
                if (!ReferenceEquals(pl.Section, selected))
                    continue;

                var hoverT = _anim.GetSectionHoverT(pl.Section);
                var popPx = 1.0 + popMax * hoverT * 0.75;
                DrawSectionSegment(ctx, pl, alpha: 255, popPx, segRadius, playedX, dur, isEmphasized: true, showBrightBorder: true, liftColor: 0.08 + 0.06 * hoverT);
                break;
            }
        }
    }

    private static void DrawSectionSegment(
        DrawingContext ctx,
        in TimelineSectionPlacement pl,
        byte alpha,
        double popPx,
        double cornerRadius,
        double playedX,
        double dur,
        bool isEmphasized,
        bool showBrightBorder,
        double liftColor)
    {
        var width = Math.Max(0, pl.X1 - pl.X0);
        if (width <= 0)
            return;

        var rect = new Rect(pl.X0, pl.Top - popPx, width, pl.Height + popPx * 2.0);
        var baseColor = liftColor > 0.001 ? LerpColor(pl.Section.SectionColor, Colors.White, liftColor) : pl.Section.SectionColor;
        var fill = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
        var r = Math.Min(cornerRadius, Math.Min(rect.Width / 2.0, rect.Height / 2.0));

        if (isEmphasized && width >= 4.0)
        {
            var haloRect = rect.Inflate(1.0);
            var haloR = Math.Min(r + 1.0, Math.Min(haloRect.Width / 2.0, haloRect.Height / 2.0));
            ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(175, 18, 15, 14)), 1.25), haloRect, haloR, haloR);
        }

        ctx.DrawRectangle(fill, null, rect, r, r);

        using (ctx.PushClip(new RoundedRect(rect, r)))
        {
            // Subtle top-edge highlight gives bars tactile definition across overlapping lanes.
            if (rect.Height >= 4.0)
            {
                ctx.DrawRectangle(
                    new SolidColorBrush(_sectionTopHighlightColor),
                    null,
                    new Rect(rect.X, rect.Y, rect.Width, 1.0));
            }

            // Crisp played-progress cue that preserves the section's true hue on both sides of the playhead.
            if (dur > 0 && playedX > pl.X0)
            {
                var playedW = Math.Min(playedX, pl.X1) - pl.X0;
                if (playedW > 0.5)
                {
                    ctx.DrawRectangle(
                        new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                        null,
                        new Rect(pl.X0, rect.Y, playedW, rect.Height));

                    if (rect.Height >= 5.0)
                    {
                        ctx.DrawRectangle(
                            new SolidColorBrush(Color.FromArgb(165, 255, 255, 255)),
                            null,
                            new Rect(pl.X0, rect.Bottom - 1.5, playedW, 1.5));
                    }
                }
            }
        }

        if (showBrightBorder && width >= 3.0)
        {
            byte borderAlpha = isEmphasized ? (byte)235 : (byte)205;
            double thickness = isEmphasized ? 1.5 : 1.25;
            var borderBrush = new SolidColorBrush(Color.FromArgb(borderAlpha, 255, 255, 255));
            ctx.DrawRectangle(null, new Pen(borderBrush, thickness), rect.Deflate(thickness / 2.0), r, r);
        }
        else if (width >= 4.0)
        {
            ctx.DrawRectangle(null, new Pen(new SolidColorBrush(_sectionOutlineColor), 0.75), rect.Deflate(0.375), r, r);
        }
    }

    private void DrawHoverSeekPreview(
        DrawingContext ctx,
        TimelineTrackMetrics metrics,
        in TimelineProjection p,
        double playedX,
        double dur)
    {
        if (_anim.HoverPreviewAlpha <= 0.005 || !_hoverX.HasValue || dur <= 0 || _isDraggingMarker)
            return;

        var alpha = _anim.HoverPreviewAlpha;
        var hx = p.ClampX(_hoverX.Value);
        var trackRect = new Rect(p.X, metrics.TrackTop, p.Width, metrics.TrackHeight);
        var cornerR = Math.Min(metrics.TrackHeight / 2.0, 5.5);

        using (ctx.PushClip(new RoundedRect(trackRect, cornerR)))
        {
            if (hx > playedX + 0.5)
            {
                // Hovering ahead of playhead: crisp YouTube-style left-to-right preview highlight.
                var previewColor = Color.FromArgb((byte)Math.Round(60 * alpha), 255, 255, 255);
                ctx.DrawRectangle(
                    new SolidColorBrush(previewColor),
                    null,
                    new Rect(playedX, metrics.TrackTop, hx - playedX, metrics.TrackHeight));
            }
            else if (hx < playedX - 0.5)
            {
                // Hovering behind playhead: brighten up to cursor and gently dim the tail past it.
                var leadColor = Color.FromArgb((byte)Math.Round(38 * alpha), 255, 255, 255);
                var tailDimColor = Color.FromArgb((byte)Math.Round(72 * alpha), 0, 0, 0);
                if (hx > p.X)
                {
                    ctx.DrawRectangle(
                        new SolidColorBrush(leadColor),
                        null,
                        new Rect(p.X, metrics.TrackTop, hx - p.X, metrics.TrackHeight));
                }

                ctx.DrawRectangle(
                    new SolidColorBrush(tailDimColor),
                    null,
                    new Rect(hx, metrics.TrackTop, playedX - hx, metrics.TrackHeight));
            }
        }

        // Crisp vertical hover hairline
        var lineBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(210 * alpha), 255, 255, 255));
        ctx.DrawRectangle(lineBrush, null, new Rect(hx - 0.75, metrics.TrackTop - 2.5, 1.5, metrics.TrackHeight + 5.0));
    }

    private void DrawLoopingActiveOverlay(
        DrawingContext ctx,
        List<LoopSection> selectedList,
        (TimeSpan Start, TimeSpan End)? mergedSpan,
        TimelineTrackMetrics metrics,
        in TimelineProjection p)
    {
        if (!LoopingActive || selectedList.Count == 0 || p.Span <= _viewEpsilon)
            return;

        TimeSpan start, end;
        if (selectedList.Count > 1 && mergedSpan.HasValue)
        {
            (start, end) = mergedSpan.Value;
        }
        else if (selectedList[0].StartTime.HasValue && selectedList[0].EndTime.HasValue)
        {
            start = selectedList[0].StartTime!.Value;
            end = selectedList[0].EndTime!.Value;
        }
        else
        {
            return;
        }

        if (end <= start)
            return;

        var x0 = p.ClampX(p.XFromTime(start));
        var x1 = p.ClampX(p.XFromTime(end));
        var trackRect = new Rect(p.X, metrics.TrackTop, p.Width, metrics.TrackHeight);
        var cornerR = Math.Min(metrics.TrackHeight / 2.0, 5.5);

        using (ctx.PushClip(new RoundedRect(trackRect, cornerR)))
        {
            var scrim = new SolidColorBrush(_loopInactiveScrimColor);
            if (x0 > p.X)
                ctx.DrawRectangle(scrim, null, new Rect(p.X, metrics.TrackTop, x0 - p.X, metrics.TrackHeight));

            if (x1 < p.Right)
                ctx.DrawRectangle(scrim, null, new Rect(x1, metrics.TrackTop, p.Right - x1, metrics.TrackHeight));
        }

        // Luminous top rail marking the armed loop span clearly without darkening other sections
        if (x1 > x0 + 1.0)
        {
            var railColor = selectedList.Count > 1
                ? _multiSelectColor
                : LerpColor(selectedList[0].SectionColor, Colors.White, 0.45);
            ctx.DrawRectangle(
                new SolidColorBrush(railColor),
                null,
                new Rect(x0, metrics.TrackTop - 3.5, x1 - x0, 2.25), 1.1, 1.1);
        }
    }

    private void DrawAudioPreviewHighlight(DrawingContext ctx, TimelineTrackMetrics metrics, in TimelineProjection p)
    {
        if (!IsAudioPreviewingBoundary
            || !AudioPreviewWindowStart.HasValue
            || !AudioPreviewWindowEnd.HasValue
            || p.Span <= _viewEpsilon)
        {
            return;
        }

        var start = AudioPreviewWindowStart.Value;
        var end = AudioPreviewWindowEnd.Value;
        if (end <= start || !p.Intersects(start, end))
            return;

        var (x0, x1) = p.BarExtent(start, end, 3.0);
        var rect = new Rect(x0, metrics.TrackTop - 2.0, Math.Max(3.0, x1 - x0), metrics.TrackHeight + 4.0);
        ctx.DrawRectangle(
            new SolidColorBrush(_audioPreviewFillColor),
            new Pen(new SolidColorBrush(_audioPreviewEdgeColor), 1.0),
            rect, 2.0, 2.0);
    }

    private void DrawTrimHandles(
        DrawingContext ctx,
        List<LoopSection> selectedList,
        (TimeSpan Start, TimeSpan End)? mergedSpan,
        TimelineTrackMetrics metrics,
        in TimelineProjection p)
    {
        if (selectedList.Count == 0 || p.Span <= _viewEpsilon)
            return;

        if (selectedList.Count > 1 && mergedSpan.HasValue)
        {
            var xStart = p.XFromTime(mergedSpan.Value.Start);
            var xEnd = p.XFromTime(mergedSpan.Value.End);
            var maxLip = Math.Max(0, (xEnd - xStart) / 2.0 - 2.5);
            DrawSingleTrimHandle(ctx, xStart, metrics, _multiSelectColor, hoverT: 0, draggable: false, isStart: true, maxLip, p);
            DrawSingleTrimHandle(ctx, xEnd, metrics, _multiSelectColor, hoverT: 0, draggable: false, isStart: false, maxLip, p);
            return;
        }

        var section = selectedList[0];
        if (!section.StartTime.HasValue || !section.EndTime.HasValue)
            return;

        var xS = p.XFromTime(section.StartTime.Value);
        var xE = p.XFromTime(section.EndTime.Value);
        var color = section.SectionColor;
        var draggable = !IsLocked;

        if (draggable)
        {
            AddHandleHit(xS, metrics, isStart: true, p);
            AddHandleHit(xE, metrics, isStart: false, p);
        }

        var startHoverT = _isDraggingMarker && _isDraggingStartMarker ? 1.0 : _anim.StartHandleHoverT;
        var endHoverT = _isDraggingMarker && !_isDraggingStartMarker ? 1.0 : _anim.EndHandleHoverT;
        var maxBracketLip = Math.Max(0, (xE - xS) / 2.0 - 4.0);

        DrawSingleTrimHandle(ctx, xS, metrics, color, startHoverT, draggable, isStart: true, maxBracketLip, p);
        DrawSingleTrimHandle(ctx, xE, metrics, color, endHoverT, draggable, isStart: false, maxBracketLip, p);
    }

    private void AddHandleHit(double x, TimelineTrackMetrics metrics, bool isStart, in TimelineProjection p)
    {
        if (x < p.X - _handleGrabTolerance || x > p.Right + _handleGrabTolerance)
            return;

        var overhang = 6.5;
        _handleHits.Add((
            new Rect(x - _handleGrabTolerance, metrics.TrackTop - overhang, _handleGrabTolerance * 2.0, metrics.TrackHeight + overhang * 2.0),
            isStart));
    }

    private static void DrawSingleTrimHandle(
        DrawingContext ctx,
        double x,
        TimelineTrackMetrics metrics,
        Color color,
        double hoverT,
        bool draggable,
        bool isStart,
        double maxLipWidth,
        in TimelineProjection p)
    {
        if (x < p.X - 6.0 || x > p.Right + 6.0)
            return;

        var width = draggable ? Lerp(5.0, 6.8, hoverT) : 3.5;
        var overhang = draggable ? Lerp(4.5, 6.5, hoverT) : 3.5;
        var top = metrics.TrackTop - overhang;
        var height = metrics.TrackHeight + overhang * 2.0;

        var bodyColor = draggable
            ? LerpColor(color, Colors.White, 0.25 + 0.25 * hoverT)
            : Color.FromArgb(220, color.R, color.G, color.B);

        var bodyBrush = new SolidColorBrush(bodyColor);
        var stroke = new Pen(new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)), 0.9);

        // Subtle inward-pointing bracket lips ([ for start, ] for end) clarify loop direction.
        var lipW = Math.Min(maxLipWidth, draggable ? Lerp(4.5, 5.5, hoverT) : 3.5);
        if (lipW >= 1.5)
        {
            var lipH = 2.5;
            var lipX = isStart ? x : x - lipW;
            ctx.DrawRectangle(bodyBrush, stroke, new Rect(lipX, top, lipW, lipH), 1.0, 1.0);
            ctx.DrawRectangle(bodyBrush, stroke, new Rect(lipX, top + height - lipH, lipW, lipH), 1.0, 1.0);
        }

        var rect = new Rect(x - width / 2.0, top, width, height);
        ctx.DrawRectangle(bodyBrush, stroke, rect, 2.2, 2.2);

        if (draggable)
        {
            var gripH = Math.Max(5.0, height * 0.44);
            var gripY = top + (height - gripH) / 2.0;
            ctx.DrawRectangle(
                new SolidColorBrush(Color.FromArgb((byte)Math.Round(Lerp(175, 250, hoverT)), 255, 255, 255)),
                null,
                new Rect(x - 0.6, gripY, 1.2, gripH), 0.6, 0.6);
        }
    }

    private void DrawPlayhead(DrawingContext ctx, TimelineTrackMetrics metrics, in TimelineProjection p, double dur)
    {
        if (dur <= 0)
            return;

        var headX = p.XFromSeconds(_displayFraction * dur);
        if (!p.ContainsX(headX))
            return;

        // Crisp vertical needle cutting cleanly across all swimlanes
        var needleTop = metrics.TrackTop - 4.0;
        var needleHeight = metrics.TrackHeight + 8.0;
        ctx.DrawRectangle(
            Brushes.White,
            new Pen(new SolidColorBrush(Color.FromArgb(175, 0, 0, 0)), 0.85),
            new Rect(headX - 1.0, needleTop, 2.0, needleHeight),
            1.0, 1.0);

        // Top-anchored scrubber head stays clear of the loop-start trim handle when parked on it.
        var knobT = _isScrubbing ? 1.0 : _anim.TrackHoverT;
        var diameter = Lerp(8.0, 12.0, knobT);
        var radius = diameter / 2.0;
        var headCenterY = Math.Max(radius + 1.5, metrics.TrackTop - 4.5);

        ctx.DrawEllipse(
            new SolidColorBrush(Color.FromArgb((byte)Math.Round(Lerp(135, 185, knobT)), 0, 0, 0)),
            null,
            new Point(headX, headCenterY),
            radius + 1.3, radius + 1.3);

        ctx.DrawEllipse(
            Brushes.White,
            null,
            new Point(headX, headCenterY),
            radius, radius);
    }

    private void DrawGroupBrackets(
        DrawingContext ctx,
        in TimelineProjection p,
        double trackBottom,
        List<TimelineGroupRowPlacement> groupPlacements,
        HashSet<LoopSection> selectedSet)
    {
        if (p.Span <= _viewEpsilon || groupPlacements.Count == 0)
            return;

        for (int i = 0; i < groupPlacements.Count; i++)
        {
            var placement = groupPlacements[i];
            if (!p.Intersects(placement.StartTime, placement.EndTime))
                continue;

            var (xs, xe) = p.BarExtent(placement.StartTime, placement.EndTime, _minBarWidth);
            if (xe - xs > 4.0)
            {
                xs += 1.0;
                xe -= 1.0;
            }

            var top = trackBottom + _groupBracketGap + placement.Row * (_groupBracketHeight + _groupBracketRowGap);
            var bottom = top + _groupBracketHeight;

            var members = placement.Group.Sections.Where(s => s.StartTime.HasValue && s.EndTime.HasValue).ToList();
            bool isActive = members.Count > 0 && members.All(selectedSet.Contains);
            bool isHovered = members.Any(s => _anim.GetSectionHoverT(s) > 0.05);

            byte alpha = isActive ? (byte)255 : isHovered ? (byte)245 : (byte)205;
            double strokeThickness = isActive ? 2.5 : isHovered ? 2.3 : 2.0;

            var baseColor = placement.Group.BaseColor;
            var strokeColor = isActive || isHovered ? LerpColor(baseColor, Colors.White, 0.22) : baseColor;
            var pen = new Pen(
                new SolidColorBrush(Color.FromArgb(alpha, strokeColor.R, strokeColor.G, strokeColor.B)),
                strokeThickness,
                lineCap: PenLineCap.Round,
                lineJoin: PenLineJoin.Round);

            var startVisible = p.ContainsX(p.XFromTime(placement.StartTime));
            var endVisible = p.ContainsX(p.XFromTime(placement.EndTime));

            var geometry = new StreamGeometry();
            using (var sgc = geometry.Open())
            {
                if (startVisible)
                {
                    sgc.BeginFigure(new Point(xs, top), isFilled: false);
                    sgc.LineTo(new Point(xs, bottom));
                }
                else
                {
                    sgc.BeginFigure(new Point(xs, bottom), isFilled: false);
                }

                sgc.LineTo(new Point(xe, bottom));

                if (endVisible)
                    sgc.LineTo(new Point(xe, top));

                sgc.EndFigure(isClosed: false);
            }

            ctx.DrawGeometry(null, pen, geometry);
        }
    }

    private void DrawOverviewStrip(DrawingContext ctx, List<LoopSection> sections, double dur)
    {
        var o = OverviewProjection;
        var well = new Rect(o.X, OverviewTop, o.Width, _overviewHeight);
        if (well.Height <= 0 || well.Width <= 0)
            return;

        using (ctx.PushOpacity(_anim.OverviewRevealT))
        {
            ctx.DrawRectangle(new SolidColorBrush(_overviewWellColor), null, well, _overviewRadius, _overviewRadius);

            var interior = well.Deflate(_overviewRimThickness);
            if (interior.Width > 0 && interior.Height > 0)
            {
                using (ctx.PushClip(new RoundedRect(interior, _overviewRadius)))
                {
                    for (int i = 0; i < sections.Count; i++)
                    {
                        var s = sections[i];
                        if (!s.StartTime.HasValue || !s.EndTime.HasValue || !o.Intersects(s.StartTime.Value, s.EndTime.Value))
                            continue;

                        var (x0, x1) = o.BarExtent(s.StartTime.Value, s.EndTime.Value, 1.0);
                        var c = s.SectionColor;
                        ctx.DrawRectangle(
                            new SolidColorBrush(Color.FromArgb(220, c.R, c.G, c.B)),
                            null,
                            new Rect(x0, interior.Y, Math.Max(1.5, x1 - x0), interior.Height));
                    }

                    var (wx0, wx1) = OverviewWindowExtent(o);
                    var scrim = new SolidColorBrush(_overviewScrimColor);
                    if (wx0 > interior.X)
                        ctx.DrawRectangle(scrim, null, new Rect(interior.X, interior.Y, wx0 - interior.X, interior.Height));
                    if (wx1 < interior.Right)
                        ctx.DrawRectangle(scrim, null, new Rect(wx1, interior.Y, interior.Right - wx1, interior.Height));

                    var edge = new SolidColorBrush(_overviewWindowEdgeColor);
                    ctx.DrawRectangle(edge, null, new Rect(wx0, interior.Y, _overviewWindowEdgeWidth, interior.Height));
                    ctx.DrawRectangle(edge, null, new Rect(wx1 - _overviewWindowEdgeWidth, interior.Y, _overviewWindowEdgeWidth, interior.Height));
                }
            }

            ctx.DrawRectangle(
                null,
                new Pen(new SolidColorBrush(_overviewRimColor), _overviewRimThickness),
                well.Deflate(_overviewRimThickness / 2.0),
                _overviewRadius, _overviewRadius);

            var headX = o.XFromSeconds(_displayFraction * dur);
            if (o.ContainsX(headX))
            {
                var top = well.Y - _overviewPlayheadOverhang;
                var height = well.Height + _overviewPlayheadOverhang * 2.0;
                ctx.DrawRectangle(
                    Brushes.White,
                    new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 0.5),
                    new Rect(headX - _overviewPlayheadWidth / 2.0, top, _overviewPlayheadWidth, height),
                    1.0, 1.0);
            }
        }
    }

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

    private void DrawGlow(DrawingContext ctx, double w, double trackTop, double trackHeight)
    {
        const double YExpand = 18.0;
        const double HFade = 0.06;

        var color = _anim.IsDownbeatGlow ? _downbeatGlowColor : _normalGlowColor;
        var peakAlphaScale = _anim.IsDownbeatGlow ? 150.0 : 110.0;
        var peakA = (byte)(_anim.GlowIntensity * peakAlphaScale);
        var fade = Color.FromArgb(0, color.R, color.G, color.B);
        var peak = Color.FromArgb(peakA, color.R, color.G, color.B);
        var rect = new Rect(0, trackTop - YExpand, w, trackHeight + YExpand * 2.0);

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
                new GradientStop(Colors.White, HFade),
                new GradientStop(Colors.White, 1.0 - HFade),
                new GradientStop(Colors.Transparent, 1.0),
            }
        };

        using (ctx.PushOpacityMask(hMask, rect))
            ctx.DrawRectangle(brush, null, rect);
    }

    private static (TimeSpan Start, TimeSpan End)? ComputeMergedSpan(List<LoopSection> selectedList)
    {
        if (selectedList.Count <= 1)
            return null;

        var valid = selectedList.Where(s => s.StartTime.HasValue && s.EndTime.HasValue).ToList();
        if (valid.Count == 0)
            return null;

        return (valid.Min(s => s.StartTime!.Value), valid.Max(s => s.EndTime!.Value));
    }

    // --- Coordinate & Hover Helpers ---

    private double PositionToFraction(double x)
    {
        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return 0;

        var p = TrackProjection;
        return Math.Clamp(Math.Clamp(p.SecondsFromX(x), p.Start, p.End) / dur, 0, 1);
    }

    private TimeSpan XToTime(double x) =>
        TimeSpan.FromSeconds(PositionToFraction(x) * Duration.TotalSeconds);

    private void SyncHoveredSectionAnimationTargets()
    {
        if (_hoveredSection != null)
            _anim.SetHoveredSections([_hoveredSection]);
        else
            _anim.SetHoveredSections(ExternalPreviewedLoopSections);

        EnsureRenderTimerRunning();
        InvalidateVisual();
    }

    private void UpdateHoverState(Point pos)
    {
        _lastPointerPos = pos;
        var dur = Duration.TotalSeconds;
        bool overOverview = IsZoomed && pos.Y >= OverviewBandTop;

        if (dur <= 0 || overOverview || !TrackProjection.ContainsX(pos.X))
        {
            _hoverX = null;
            _anim.HoverPreviewTarget = 0.0;
            _anim.TrackHoverTarget = overOverview ? 0.0 : (_isPointerInside ? 1.0 : 0.0);
            _anim.StartHandleHoverTarget = 0.0;
            _anim.EndHandleHoverTarget = 0.0;
            SetHoveredSection(null);
            UpdateCursor(pos, overOverview);
            HoverPreviewChanged?.Invoke(this, null);
            EnsureRenderTimerRunning();
            return;
        }

        _hoverX = pos.X;
        _anim.TrackHoverTarget = 1.0;

        // Handle hover takes precedence over seek preview
        bool overStartHandle = false;
        bool overEndHandle = false;
        if (!IsLocked)
        {
            for (int i = 0; i < _handleHits.Count; i++)
            {
                if (_handleHits[i].Bounds.Contains(pos))
                {
                    if (_handleHits[i].IsStart)
                        overStartHandle = true;
                    else
                        overEndHandle = true;
                }
            }
        }

        _anim.StartHandleHoverTarget = overStartHandle ? 1.0 : 0.0;
        _anim.EndHandleHoverTarget = overEndHandle ? 1.0 : 0.0;
        _anim.HoverPreviewTarget = (overStartHandle || overEndHandle) ? 0.0 : 1.0;

        var hoverTime = XToTime(pos.X);
        var sections = LoopSections?.ToList() ?? [];
        var primarySection = TimelineSectionLayout.HitTestSection(_lastPlacements, pos);
        var overlapping = TimelineSectionLayout.GetSectionsAtTime(sections, hoverTime);
        if (primarySection == null && overlapping.Count > 0)
            primarySection = overlapping[0];

        SetHoveredSection(primarySection);
        UpdateCursor(pos, overOverview: false);

        HoverPreviewChanged?.Invoke(this, new TimelineHoverPreviewState(
            AnchorX: pos.X,
            TrackPadX: _trackPadX,
            ControlWidth: Bounds.Width,
            Time: hoverTime,
            ShowPreciseTime: VisibleSpanSeconds < 30.0 || overStartHandle || overEndHandle,
            IsBoundaryDrag: false,
            DragEdge: null,
            PrimarySection: primarySection,
            OverlappingSections: overlapping));

        EnsureRenderTimerRunning();
        InvalidateVisual();
    }

    private void SetHoveredSection(LoopSection? section)
    {
        if (ReferenceEquals(_hoveredSection, section))
            return;

        _hoveredSection = section;
        SyncHoveredSectionAnimationTargets();
        PreviewedSectionsChanged?.Invoke(this, section != null ? [section] : null);
    }

    private void ClearHoverState()
    {
        _isPointerInside = false;
        _hoverX = null;
        _anim.TrackHoverTarget = 0.0;
        _anim.HoverPreviewTarget = 0.0;
        _anim.StartHandleHoverTarget = 0.0;
        _anim.EndHandleHoverTarget = 0.0;
        SetHoveredSection(null);
        Cursor = _handCursor;
        HoverPreviewChanged?.Invoke(this, null);
        EnsureRenderTimerRunning();
        InvalidateVisual();
    }

    private void UpdateCursor(Point pos, bool overOverview)
    {
        if (_isPanning)
        {
            Cursor = _panCursor;
            return;
        }

        if (_isDraggingMarker)
        {
            Cursor = _resizeCursor;
            return;
        }

        if (!overOverview && !IsLocked)
        {
            for (int i = 0; i < _handleHits.Count; i++)
            {
                if (_handleHits[i].Bounds.Contains(pos))
                {
                    Cursor = _resizeCursor;
                    return;
                }
            }
        }

        Cursor = _handCursor;
    }

    private void UpdateScrubPosition(double x)
    {
        _displayFraction = PositionToFraction(x);
        _hoverX = TrackProjection.ClampX(x);
        _anim.TrackHoverTarget = 1.0;
        _anim.HoverPreviewTarget = 0.0;

        var dur = Duration.TotalSeconds;
        var scrubTime = TimeSpan.FromSeconds(_displayFraction * dur);
        var sections = LoopSections?.ToList() ?? [];
        var overlapping = TimelineSectionLayout.GetSectionsAtTime(sections, scrubTime);
        var primary = overlapping.FirstOrDefault();

        SetHoveredSection(primary);
        EmitDisplayTime(force: true);

        if (dur > 0)
        {
            HoverPreviewChanged?.Invoke(this, new TimelineHoverPreviewState(
                AnchorX: TrackProjection.ClampX(x),
                TrackPadX: _trackPadX,
                ControlWidth: Bounds.Width,
                Time: scrubTime,
                ShowPreciseTime: VisibleSpanSeconds < 30.0,
                IsBoundaryDrag: false,
                DragEdge: null,
                PrimarySection: primary,
                OverlappingSections: overlapping));
        }

        EnsureRenderTimerRunning();
        InvalidateVisual();
    }

    private double ApplyMagneticSnap(double candidateSeconds, LoopSection activeSection, in TimelineProjection p)
    {
        var dur = Duration.TotalSeconds;
        var toleranceSec = (_snapTolerancePx / p.Width) * p.Span;
        double best = candidateSeconds;
        double bestDist = toleranceSec;

        void Consider(double target)
        {
            var dist = Math.Abs(candidateSeconds - target);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = target;
            }
        }

        Consider(0.0);
        Consider(dur);

        if (LoopSections != null)
        {
            foreach (var s in LoopSections)
            {
                if (ReferenceEquals(s, activeSection))
                    continue;

                if (s.StartTime.HasValue)
                    Consider(s.StartTime.Value.TotalSeconds);

                if (s.EndTime.HasValue)
                    Consider(s.EndTime.Value.TotalSeconds);
            }
        }

        return best;
    }

    private LoopSection? GetSoleSelectedSection()
    {
        if (SelectedLoopSections is not { } selected)
            return null;

        using var it = selected.GetEnumerator();
        if (!it.MoveNext())
            return null;

        var first = it.Current;
        return it.MoveNext() ? null : first;
    }

    // --- Pointer Events ---

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _isPointerInside = true;
        if (!IsGestureActive)
            UpdateHoverState(e.GetPosition(this));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (IsGestureActive)
            return;

        ClearHoverState();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0 || Duration.TotalSeconds <= 0)
            return;

        var pos = e.GetPosition(this);

        // Scrolling directly over a selected trim handle fine-tunes that boundary instead of zooming.
        if (!IsLocked)
        {
            for (int i = 0; i < _handleHits.Count; i++)
            {
                var (hitRect, isStart) = _handleHits[i];
                if (!hitRect.Contains(pos))
                    continue;

                var step = _normalWheelStepSec;
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                    step = _fineWheelStepSec;
                else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
                    step = _coarseWheelStepSec;

                var delta = e.Delta.Y > 0 ? step : -step;
                if (isStart)
                    StartTimeWheelRequested?.Invoke(this, delta);
                else
                    EndTimeWheelRequested?.Invoke(this, delta);

                e.Handled = true;
                return;
            }
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            if (!IsZoomed)
                return;

            PanByPixels(e.Delta.Y * TrackWidth * _wheelPanFraction);
        }
        else
        {
            ZoomAt(pos.X, Math.Pow(_zoomStep, -Math.Clamp(e.Delta.Y, -3, 3)));
        }

        if (!IsGestureActive && _isPointerInside)
            UpdateHoverState(pos);

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);

        if (_isDraggingOverview)
        {
            UpdateOverviewDrag(pos.X);
            return;
        }

        if (_isPanning)
        {
            PanByPixels(pos.X - _panLastX);
            _panLastX = pos.X;
            return;
        }

        if (_isDraggingMarker)
        {
            HandleMarkerDragMoved(pos.X, e.KeyModifiers);
            return;
        }

        if (_isScrubbing)
        {
            UpdateScrubPosition(pos.X);
            return;
        }

        _isPointerInside = true;
        UpdateHoverState(pos);
    }

    private void HandleMarkerDragMoved(double pointerX, KeyModifiers modifiers)
    {
        var dur = Duration.TotalSeconds;
        var section = GetSoleSelectedSection();
        if (dur <= 0 || section == null)
            return;

        var p = TrackProjection;
        var dx = pointerX - _markerDragLastX;
        _markerDragLastX = pointerX;

        var scale = modifiers.HasFlag(KeyModifiers.Shift) ? _precisionDragScale : 1.0;
        _markerDragSeconds = Math.Clamp(_markerDragSeconds + (dx / p.Width) * p.Span * scale, 0.0, dur);

        var appliedSeconds = _markerDragSeconds;
        if (!modifiers.HasFlag(KeyModifiers.Alt) && !modifiers.HasFlag(KeyModifiers.Shift))
            appliedSeconds = ApplyMagneticSnap(appliedSeconds, section, p);

        var currentEdge = _isDraggingStartMarker ? BoundaryEdge.Start : BoundaryEdge.End;
        var (startSec, endSec, activeEdge) = TimelineSectionLayout.ResolveBoundaryDrag(
            appliedSeconds,
            _markerDragPivotSeconds,
            currentEdge,
            dur,
            LoopSection.MinDuration.TotalSeconds);

        _isDraggingStartMarker = activeEdge == BoundaryEdge.Start;
        var newStart = TimeSpan.FromSeconds(startSec);
        var newEnd = TimeSpan.FromSeconds(endSec);

        LoopRangeDragMoved?.Invoke(this, (newStart, newEnd, activeEdge));

        var actualTime = (_isDraggingStartMarker ? section.StartTime : section.EndTime)
            ?? (_isDraggingStartMarker ? newStart : newEnd);
        var anchorX = p.ClampX(p.XFromTime(actualTime));

        HoverPreviewChanged?.Invoke(this, new TimelineHoverPreviewState(
            AnchorX: anchorX,
            TrackPadX: _trackPadX,
            ControlWidth: Bounds.Width,
            Time: actualTime,
            ShowPreciseTime: true,
            IsBoundaryDrag: true,
            DragEdge: activeEdge,
            PrimarySection: section,
            OverlappingSections: [section]));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        var pos = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;

        if (props.IsMiddleButtonPressed)
        {
            if (!IsZoomed)
                return;

            _isPanning = true;
            _panLastX = pos.X;
            _followSuspended = true;
            Cursor = _panCursor;
            HoverPreviewChanged?.Invoke(this, null);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
            return;

        if (IsZoomed && pos.Y >= OverviewBandTop)
        {
            BeginOverviewDrag(pos.X);
            HoverPreviewChanged?.Invoke(this, null);
            e.Pointer.Capture(this);
            return;
        }

        if (!IsLocked && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            for (int i = 0; i < _handleHits.Count; i++)
            {
                var (hitRect, isStart) = _handleHits[i];
                if (!hitRect.Contains(pos))
                    continue;

                var selected = GetSoleSelectedSection();
                if (selected == null)
                    break;

                _isDraggingMarker = true;
                _isDraggingStartMarker = isStart;
                _markerDragLastX = pos.X;
                _markerDragSeconds = (isStart ? selected.StartTime : selected.EndTime)?.TotalSeconds
                    ?? XToTime(pos.X).TotalSeconds;
                _markerDragPivotSeconds = (isStart ? selected.EndTime : selected.StartTime)?.TotalSeconds
                    ?? _markerDragSeconds;
                Cursor = _resizeCursor;
                e.Pointer.Capture(this);
                HandleMarkerDragMoved(pos.X, e.KeyModifiers);
                return;
            }
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var clickedSection = TimelineSectionLayout.HitTestSection(_lastPlacements, pos);
            if (clickedSection != null)
            {
                LoopSectionClicked?.Invoke(this, clickedSection);
                return;
            }
        }

        if (e.ClickCount == 2)
        {
            var doubleClicked = TimelineSectionLayout.HitTestSection(_lastPlacements, pos);
            if (doubleClicked != null)
            {
                SectionDoubleClicked?.Invoke(this, doubleClicked);
                return;
            }
        }

        _isScrubbing = true;
        UpdateScrubPosition(pos.X);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);

        if (_isPanning || _isDraggingOverview)
        {
            _isPanning = false;
            _isDraggingOverview = false;
            e.Pointer.Capture(null);
            if (_isPointerInside)
                UpdateHoverState(pos);
            else
                ClearHoverState();
            return;
        }

        if (_isDraggingMarker)
        {
            _isDraggingMarker = false;
            e.Pointer.Capture(null);
            MarkerDragCompleted?.Invoke(this, EventArgs.Empty);
            if (_isPointerInside)
                UpdateHoverState(pos);
            else
                ClearHoverState();
            return;
        }

        if (!_isScrubbing)
            return;

        var time = XToTime(pos.X);
        _isScrubbing = false;
        var dur = Duration.TotalSeconds;
        _displayFraction = dur > 0 ? time.TotalSeconds / dur : 0;
        _followSuspended = false;
        e.Pointer.Capture(null);
        SeekRequested?.Invoke(this, time);
        EmitDisplayTime(force: true);

        if (Bounds.Contains(pos))
            UpdateHoverState(pos);
        else
            ClearHoverState();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        if (!IsGestureActive)
            return;

        bool wasDraggingMarker = _isDraggingMarker;
        _isScrubbing = false;
        _isDraggingMarker = false;
        _isPanning = false;
        _isDraggingOverview = false;

        var dur = Duration.TotalSeconds;
        _displayFraction = dur > 0 ? Math.Clamp(CurrentTime.TotalSeconds / dur, 0, 1) : 0;
        ClearHoverState();

        if (wasDraggingMarker)
            MarkerDragCompleted?.Invoke(this, EventArgs.Empty);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
}
