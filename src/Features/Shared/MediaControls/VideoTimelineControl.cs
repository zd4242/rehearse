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

    private static readonly Color _multiSelectColor = Color.FromArgb(255, 64, 196, 255);
    private static readonly Color _playedFillColor = Color.FromArgb(90, 220, 210, 200);
    private static readonly Color _glowColor = Colors.White;

    private const byte _markerAlphaNoActiveSection = 180;
    private const byte _markerAlphaOtherActiveSection = 110;
    private const byte _barFillAlphaNoActiveSection = 160;
    private const byte _barFillAlphaOtherActiveSection = 90;

    // --- State ---
    private bool _isScrubbing;
    private double _displayFraction;
    private double? _previewFraction;
    private DispatcherTimer? _previewClearTimer;
    private readonly List<(Rect Bounds, LoopSection Section)> _sectionBodyHits = [];
    private readonly List<(Rect Bounds, bool IsStart)> _timeLabelHits = [];
    private bool _isDraggingMarker;
    private bool _isDraggingStartMarker;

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
    private double TrackWidth => Bounds.Width - _trackPadX * 2;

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
        InvalidateVisual();
    }

    private void OnInterpTimerTick(object? sender, EventArgs e)
    {
        if (_isScrubbing || _isDraggingMarker)
            return;

        var dur = Duration.TotalSeconds;
        if (dur <= 0)
            return;

        var elapsedSec = _interpStopwatch.Elapsed.TotalSeconds * PlaybackRate;
        var predicted = Math.Clamp(_interpBaselineTime.TotalSeconds + elapsedSec, 0, dur);

        _displayFraction = predicted / dur;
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

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var dur = Duration.TotalSeconds;
        var tw = TrackWidth;
        var tx = _trackPadX;
        var trackY = (h - _trackHeight) / 2;
        var trackCY = h / 2;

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

        DrawSectionFills(ctx, sections, selectedList, selectedSet, mergedSpan, hoveredSection, tw, dur, trackY, tx);

        if (_displayFraction > 0)
        {
            ctx.DrawRectangle(
                new SolidColorBrush(_playedFillColor),
                null,
                new Rect(tx, trackY, Math.Min(tw * _displayFraction, tw), _trackHeight),
                _trackHeight / 2, _trackHeight / 2);
        }

        DrawSectionMarkers(ctx, sections, selectedList, selectedSet, mergedSpan, hoveredSection, tw, dur, trackY, trackCY, tx);

        DrawGroupBrackets(ctx, tw, dur, trackY, tx, selectedSet);

        DrawPlayhead(ctx, tx, tw, trackY);

        DrawLoopTimingLabels(ctx, selectedList, mergedSpan, tw, dur, trackY, tx);

        DrawTimeLabel(ctx, dur, w, h, tx, tw);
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
        double tw, double dur, double trackY, double tx)
    {
        bool isMultiSelect = selectedList.Count > 1;
        bool anyActive = selectedList.Count > 0;
        byte inactiveFillAlpha = anyActive ? _barFillAlphaOtherActiveSection : _barFillAlphaNoActiveSection;

        for (int i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (dur <= 0 || !section.StartTime.HasValue || !section.EndTime.HasValue) continue;
            if (selectedSet.Contains(section)) continue;
            if (IsEncapsulated(section, mergedSpan)) continue;
            if (section == hoveredSection) continue;

            DrawSectionFill(ctx, section, tw, dur, trackY, alpha: inactiveFillAlpha, xOffset: tx);
        }

        if (isMultiSelect && mergedSpan.HasValue)
        {
            for (int i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                if (!selectedSet.Contains(section)) continue;
                if (dur <= 0 || !section.StartTime.HasValue || !section.EndTime.HasValue) continue;
                DrawSectionFill(ctx, section, tw, dur, trackY, alpha: 80, xOffset: tx);
            }

            var xMs = tx + TimeToX(mergedSpan.Value.Start, tw, dur);
            var xMe = tx + TimeToX(mergedSpan.Value.End, tw, dur);
            if (xMe < xMs + 1) xMe = xMs + 1;
            ctx.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(210, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B)),
                null,
                new Rect(xMs, trackY - 3.1, xMe - xMs, _trackHeight + 6.3));

            if (hoveredSection != null && dur > 0 && hoveredSection.StartTime.HasValue && hoveredSection.EndTime.HasValue
                && !IsEncapsulated(hoveredSection, mergedSpan))
                DrawSectionFill(ctx, hoveredSection, tw, dur, trackY, alpha: 215, vertOverflow: 3.1, xOffset: tx);
        }
        else if (selectedList.Count == 1)
        {
            var section = selectedList[0];
            if (dur > 0 && section.StartTime.HasValue && section.EndTime.HasValue)
                DrawSectionFill(ctx, section, tw, dur, trackY,
                    alpha: 215, vertOverflow: 3.1, xOffset: tx);
        }
    }

    private void DrawSectionMarkers(DrawingContext ctx, List<LoopSection> sections,
        List<LoopSection> selectedList, HashSet<LoopSection> selectedSet,
        (TimeSpan Start, TimeSpan End)? mergedSpan, LoopSection? hoveredSection,
        double tw, double dur, double trackY, double trackCY, double tx)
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
            if (dur <= 0 || !section.StartTime.HasValue || !section.EndTime.HasValue) continue;

            var baseColor = section.SectionColor;
            var xStart = tx + TimeToX(section.StartTime.Value, tw, dur);
            var xEnd = tx + TimeToX(section.EndTime.Value, tw, dur);

            var hitRect = new Rect(xStart, activeMarkerTop, xEnd - xStart, activeMarkerHeight);
            _sectionBodyHits.Add((hitRect, section));

            bool isSelected = selectedSet.Contains(section);
            if (isSelected || IsEncapsulated(section, mergedSpan) || section == hoveredSection) continue;

            DrawMarker(ctx, xStart, markerTop, markerHeight, trackCY, Color.FromArgb(inactiveMarkerAlpha, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true);
            DrawMarker(ctx, xEnd, markerTop, markerHeight, trackCY, Color.FromArgb(inactiveMarkerAlpha, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false);
        }

        // Second pass: active marker(s) drawn last at full opacity so nothing bleeds through
        if (!isMultiSelect && selectedList.Count == 1)
        {
            var section = selectedList[0];
            var idx = sections.IndexOf(section);
            if (idx >= 0 && section.StartTime.HasValue && section.EndTime.HasValue)
            {
                var baseColor = section.SectionColor;
                var xStart = tx + TimeToX(section.StartTime.Value, tw, dur);
                var xEnd = tx + TimeToX(section.EndTime.Value, tw, dur);
                DrawMarker(ctx, xStart, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true, widthOverride: 4.0);
                DrawMarker(ctx, xEnd, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false, widthOverride: 4.0);
            }
        }

        if (isMultiSelect && mergedSpan.HasValue)
        {
            var multiSelectFull = Color.FromArgb(255, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B);
            DrawMarker(ctx, tx + TimeToX(mergedSpan.Value.Start, tw, dur), activeMarkerTop, activeMarkerHeight, trackCY, multiSelectFull, isStartMarker: true, widthOverride: 3.5);
            DrawMarker(ctx, tx + TimeToX(mergedSpan.Value.End, tw, dur), activeMarkerTop, activeMarkerHeight, trackCY, multiSelectFull, isStartMarker: false, widthOverride: 3.5);

            if (hoveredSection != null && hoveredSection.StartTime.HasValue && hoveredSection.EndTime.HasValue
                && !IsEncapsulated(hoveredSection, mergedSpan))
            {
                var baseColor = hoveredSection.SectionColor;
                var xStart = tx + TimeToX(hoveredSection.StartTime.Value, tw, dur);
                var xEnd = tx + TimeToX(hoveredSection.EndTime.Value, tw, dur);
                DrawMarker(ctx, xStart, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true, widthOverride: 4.0);
                DrawMarker(ctx, xEnd, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false, widthOverride: 4.0);
            }
        }
    }

    private void DrawGroupBrackets(DrawingContext ctx, double tw, double dur, double trackY, double tx, HashSet<LoopSection> selectedSet)
    {
        if (dur <= 0) return;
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

            var xs = tx + TimeToX(minStart, tw, dur);
            var xe = tx + TimeToX(maxEnd, tw, dur);
            if (xe < xs + 1) xe = xs + 1;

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

    private void DrawPlayhead(DrawingContext ctx, double tx, double tw, double trackY)
    {
        var headX = tx + tw * _displayFraction;
        var top = trackY - _markerOverhang;
        var height = _trackHeight + _markerOverhang * 2;
        var stroke = new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 0.5);
        ctx.DrawRectangle(new SolidColorBrush(Colors.White), stroke,
            new Rect(headX - _playheadWidth / 2, top, _playheadWidth, height), 1.0, 1.0);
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
        double tw, double dur, double trackY, double tx)
    {
        if (selectedList.Count == 0 || dur <= 0) return;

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

        if (startTime.HasValue)
        {
            startFt = new FormattedText(
                FormatTimeLabel(startTime.Value),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, FontSize, labelBrush);
            xStartCenter = tx + TimeToX(startTime.Value, tw, dur);
        }

        if (endTime.HasValue)
        {
            endFt = new FormattedText(
                FormatTimeLabel(endTime.Value),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, FontSize, labelBrush);
            xEndCenter = tx + TimeToX(endTime.Value, tw, dur);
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
            double lx = Math.Clamp(xStartCenter - startFt.Width / 2, tx, tx + tw - startFt.Width);
            var bgRect = new Rect(lx - LabelPadH, startY - LabelPadV, startFt.Width + LabelPadH * 2, startFt.Height + LabelPadV * 2);
            ctx.DrawRectangle(bgBrush, null, bgRect, CornerR, CornerR);
            ctx.DrawText(startFt, new Point(lx, startY));
            _timeLabelHits.Add((bgRect, true));
        }

        if (endFt != null)
        {
            double lx = Math.Clamp(xEndCenter - endFt.Width / 2, tx, tx + tw - endFt.Width);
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
        double w, double dur, double trackY, byte alpha, double vertOverflow = 0, double xOffset = 0)
    {
        const double FillInset = 0.5;
        var baseColor = section.SectionColor;
        var xStart = xOffset + TimeToX(section.StartTime!.Value, w, dur);
        var xEnd = xOffset + TimeToX(section.EndTime!.Value, w, dur);
        if (xEnd < xStart + 1) xEnd = xStart + 1;
        ctx.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
            null,
            new Rect(xStart + FillInset, trackY - vertOverflow, Math.Max(0, xEnd - xStart - FillInset * 2), _trackHeight + vertOverflow * 2));
    }

    private static void DrawMarker(DrawingContext ctx, double x, double top,
        double height, double trackCY, Color color, bool isStartMarker, double widthOverride = _markerWidth)
    {
        var brush = new SolidColorBrush(color);
        var halfW = widthOverride / 2;
        var bottom = top + height;
        const double TipDepth = 3.8;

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

    private static double TimeToX(TimeSpan t, double width, double dur) =>
        Math.Clamp(t.TotalSeconds / dur, 0, 1) * width;

    private double PositionToFraction(double x) =>
        Math.Clamp((x - _trackPadX) / TrackWidth, 0, 1);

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
        var delta = e.Delta.Y > 0 ? 0.05 : -0.05;
        foreach (var (hitRect, isStart) in _timeLabelHits)
        {
            if (!hitRect.Contains(pos)) continue;
            if (isStart) StartTimeWheelRequested?.Invoke(this, delta);
            else         EndTimeWheelRequested?.Invoke(this, delta);
            e.Handled = true;
            return;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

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
        if (dur > 0)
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
        if (_isScrubbing) return;
        _previewClearTimer?.Stop();
        _previewFraction = null;
        NotifyPreviewedSections();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        var pos = e.GetPosition(this);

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
        e.Pointer.Capture(null);
        SeekRequested?.Invoke(this, time);
        ResetPreviewClearTimer();
        InvalidateVisual();
    }
}
