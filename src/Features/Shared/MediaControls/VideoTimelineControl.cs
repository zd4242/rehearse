using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Rehearse.Models;
using System.Collections.Specialized;
using System.ComponentModel;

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

    public static readonly StyledProperty<IEnumerable<LoopSection>?> SelectedLoopSectionsProperty =
        AvaloniaProperty.Register<VideoTimelineControl, IEnumerable<LoopSection>?>(nameof(SelectedLoopSections));

    public static readonly StyledProperty<int> TickFiredCountProperty =
        AvaloniaProperty.Register<VideoTimelineControl, int>(nameof(TickFiredCount));

    public static readonly StyledProperty<bool> IsLastTickFiredProperty =
        AvaloniaProperty.Register<VideoTimelineControl, bool>(nameof(IsLastTickFired));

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

    // --- Events ---
    public event EventHandler<TimeSpan>? SeekRequested;
    public event EventHandler<LoopSection>? LoopSectionClicked;

    // --- Layout constants ---
    private const double TrackHeight  = 10.0;
    private const double ThumbRadius  = 7.5;
    private const double MarkerOverhang = 7.0;
    private const double MarkerWidth  = 2.0;
    // Horizontal inset: track stays visually padded; glow fills the full control width
    private const double TrackPadX = 8.0;

    // --- Section color palette ---
    private static readonly Color[] SectionPalette =
    [
        Color.FromArgb(255, 33,  150, 243),
        Color.FromArgb(255, 76,  175, 80),
        Color.FromArgb(255, 255, 193, 7),
        Color.FromArgb(255, 244, 67,  54),
        Color.FromArgb(255, 156, 39,  176),
    ];

    private static readonly Color _multiSelectColor  = Color.FromArgb(255, 64, 196, 255);
    private static readonly Color _playedFillColor   = Color.FromArgb(90, 220, 210, 200);
    private static readonly Color _glowColor         = Colors.White;

    // --- State ---
    private bool _isScrubbing;
    private double _displayFraction;
    private double? _previewFraction;
    private DispatcherTimer? _previewClearTimer;
    private readonly List<(Rect Bounds, LoopSection Section)> _sectionBodyHits = [];

    // --- Collection subscriptions ---
    private INotifyCollectionChanged? _sectionsCollection;
    private INotifyCollectionChanged? _selectedCollection;
    private readonly List<(LoopSection Section, PropertyChangedEventHandler Handler)> _sectionSubs = [];

    // --- Glow animation state ---
    private double _glowIntensity;
    private DispatcherTimer? _glowTimer;
    private DateTime _glowPulseStart;
    private const double _glowDurationMs = 150;

    static VideoTimelineControl()
    {
        AffectsRender<VideoTimelineControl>(
            CurrentTimeProperty, DurationProperty,
            LoopSectionsProperty, SelectedLoopSectionsProperty);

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
        }
        else if (change.Property == LoopSectionsProperty)
        {
            DetachSectionsCollection();
            _sectionsCollection = change.NewValue as INotifyCollectionChanged;
            AttachSectionsCollection(change.NewValue as IEnumerable<LoopSection>);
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
        }
        else if (change.Property == TickFiredCountProperty)
        {
            TriggerGlowPulse();
        }
    }

    // --- Glow animation ---

    private void TriggerGlowPulse()
    {
        _glowIntensity  = 1.0;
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

    private void OnInvalidatingCollectionChange(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _previewFraction = null;
        _previewClearTimer?.Stop();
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
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DetachSectionsCollection();
        if (_selectedCollection != null)
            _selectedCollection.CollectionChanged -= OnInvalidatingCollectionChange;
        _glowTimer?.Stop();
        _previewClearTimer?.Stop();
    }

    // --- Rendering ---

    public override void Render(DrawingContext ctx)
    {
        _sectionBodyHits.Clear();

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var dur = Duration.TotalSeconds;

        // Track occupies the inner region; glow uses the full control width
        var tw = w - TrackPadX * 2;
        var tx = TrackPadX;

        var trackY           = (h - TrackHeight) / 2;
        var trackCY          = h / 2;
        var markerTop        = trackY - MarkerOverhang;
        var markerHeight     = TrackHeight + MarkerOverhang * 2;
        var activeMarkerTop    = trackY - (MarkerOverhang + 3.0);
        var activeMarkerHeight = TrackHeight + (MarkerOverhang + 3.0) * 2;

        var sections = LoopSections?.ToList() ?? [];
        List<LoopSection> selectedList;
        if (_previewFraction.HasValue && dur > 0)
        {
            var previewTime = TimeSpan.FromSeconds(_previewFraction.Value * dur);
            selectedList = sections
                .Where(s => s.StartTime.HasValue && s.EndTime.HasValue
                            && previewTime >= s.StartTime.Value
                            && previewTime <= s.EndTime.Value)
                .ToList();
        }
        else
        {
            selectedList = (SelectedLoopSections ?? []).ToList();
        }
        var selectedSet  = selectedList.ToHashSet();
        bool isMultiSelect = selectedList.Count > 1;
        bool anyActive     = selectedList.Count > 0;

        TimeSpan mergedStart = default, mergedEnd = default;
        bool hasMergedSpan = false;
        if (isMultiSelect)
        {
            var validSel = selectedList.Where(s => s.StartTime.HasValue && s.EndTime.HasValue).ToList();
            if (validSel.Count > 0)
            {
                mergedStart   = validSel.Min(s => s.StartTime!.Value);
                mergedEnd     = validSel.Max(s => s.EndTime!.Value);
                hasMergedSpan = true;
            }
        }

        bool IsEncapsulated(LoopSection s)
        {
            return hasMergedSpan && s.StartTime.HasValue && s.EndTime.HasValue &&
                   s.StartTime.Value >= mergedStart && s.EndTime.Value <= mergedEnd;
        }

        // --- Glow (drawn first so the track renders on top) ---
        if (_glowIntensity > 0)
            DrawGlow(ctx, w, trackY, _glowColor);

        // --- Track background ---
        ctx.DrawRectangle(
            new SolidColorBrush(Color.FromRgb(0x40, 0x3C, 0x3A)),
            null,
            new Rect(tx, trackY, tw, TrackHeight),
            TrackHeight / 2, TrackHeight / 2);

        // --- Section fills ---
        byte inactiveFillAlpha = anyActive ? (byte)90 : (byte)160;

        for (int i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (dur <= 0 || !section.StartTime.HasValue || !section.EndTime.HasValue) continue;
            if (selectedSet.Contains(section)) continue;
            if (IsEncapsulated(section)) continue;

            DrawSectionFill(ctx, section, i, tw, dur, trackY, alpha: inactiveFillAlpha, xOffset: tx);
        }

        if (isMultiSelect && hasMergedSpan)
        {
            for (int i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                if (!selectedSet.Contains(section)) continue;
                if (dur <= 0 || !section.StartTime.HasValue || !section.EndTime.HasValue) continue;
                DrawSectionFill(ctx, section, i, tw, dur, trackY, alpha: 80, xOffset: tx);
            }

            var xMs = tx + TimeToX(mergedStart, tw, dur);
            var xMe = tx + TimeToX(mergedEnd,   tw, dur);
            if (xMe < xMs + 1) xMe = xMs + 1;
            ctx.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(210, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B)),
                null,
                new Rect(xMs, trackY - 2.0, xMe - xMs, TrackHeight + 4.0));
        }
        else if (selectedList.Count == 1)
        {
            var section = selectedList[0];
            if (dur > 0 && section.StartTime.HasValue && section.EndTime.HasValue)
                DrawSectionFill(ctx, section, sections.IndexOf(section), tw, dur, trackY,
                    alpha: 215, vertOverflow: 2.0, xOffset: tx);
        }

        // --- Played fill ---
        if (_displayFraction > 0)
        {
            ctx.DrawRectangle(
                new SolidColorBrush(_playedFillColor),
                null,
                new Rect(tx, trackY, Math.Min(tw * _displayFraction, tw), TrackHeight),
                TrackHeight / 2, TrackHeight / 2);
        }

        // --- Section boundary markers ---
        byte inactiveMarkerAlpha = anyActive ? (byte)110 : (byte)180;

        // First pass: inactive markers and hit rects
        for (int i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            if (dur <= 0 || !section.StartTime.HasValue || !section.EndTime.HasValue) continue;

            var baseColor = SectionPalette[i % SectionPalette.Length];
            var xStart = tx + TimeToX(section.StartTime.Value, tw, dur);
            var xEnd   = tx + TimeToX(section.EndTime.Value,   tw, dur);

            _sectionBodyHits.Add((new Rect(xStart, trackY - 2, xEnd - xStart, TrackHeight + 4), section));

            bool isSelected = selectedSet.Contains(section);
            if (isSelected || IsEncapsulated(section)) continue;

            DrawMarker(ctx, xStart, markerTop, markerHeight, trackCY, Color.FromArgb(inactiveMarkerAlpha, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true);
            DrawMarker(ctx, xEnd,   markerTop, markerHeight, trackCY, Color.FromArgb(inactiveMarkerAlpha, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false);
        }

        // Second pass: active marker(s) drawn last at full opacity so nothing bleeds through
        if (!isMultiSelect && selectedList.Count == 1)
        {
            var section = selectedList[0];
            var idx = sections.IndexOf(section);
            if (idx >= 0 && section.StartTime.HasValue && section.EndTime.HasValue)
            {
                var baseColor = SectionPalette[idx % SectionPalette.Length];
                var xStart = tx + TimeToX(section.StartTime.Value, tw, dur);
                var xEnd   = tx + TimeToX(section.EndTime.Value,   tw, dur);
                DrawMarker(ctx, xStart, activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: true, widthOverride: 4.0);
                DrawMarker(ctx, xEnd,   activeMarkerTop, activeMarkerHeight, trackCY,
                    Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B), isStartMarker: false, widthOverride: 4.0);
            }
        }

        if (isMultiSelect && hasMergedSpan)
        {
            var multiSelectFull = Color.FromArgb(255, _multiSelectColor.R, _multiSelectColor.G, _multiSelectColor.B);
            DrawMarker(ctx, tx + TimeToX(mergedStart, tw, dur), activeMarkerTop, activeMarkerHeight, trackCY, multiSelectFull, isStartMarker: true,  widthOverride: 3.5);
            DrawMarker(ctx, tx + TimeToX(mergedEnd,   tw, dur), activeMarkerTop, activeMarkerHeight, trackCY, multiSelectFull, isStartMarker: false, widthOverride: 3.5);
        }

        // --- Playhead ---
        var headX   = tx + tw * _displayFraction;
        var headPen = new Pen(new SolidColorBrush(Colors.White), 1.5);
        ctx.DrawLine(headPen, new Point(headX, trackCY - ThumbRadius - 1), new Point(headX, trackCY + ThumbRadius + 1));
        ctx.DrawEllipse(new SolidColorBrush(Colors.White), null, new Point(headX, trackCY), ThumbRadius, ThumbRadius);

        // --- Time label ---
        if (dur > 0 && w > 80)
        {
            var currentTs = TimeSpan.FromSeconds(Math.Clamp(_displayFraction * dur, 0, dur));
            var label = $"{FormatTime(currentTs)} / {FormatTime(Duration)}";
            var ft = new FormattedText(
                label,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI", weight: FontWeight.SemiBold),
                12,
                new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)));
            ctx.DrawText(ft, new Point(tx + tw - ft.Width - 6, (h - ft.Height) / 2));
        }
    }

    private void DrawGlow(DrawingContext ctx, double w, double trackY, Color color)
    {
        const double YExpand = 14.0;
        const double HFade   = 0.06; // fraction of width to fade on each horizontal edge

        var peakA = (byte)(_glowIntensity * 120);
        var fade  = Color.FromArgb(0,     color.R, color.G, color.B);
        var peak  = Color.FromArgb(peakA, color.R, color.G, color.B);
        var rect  = new Rect(0, trackY - YExpand, w, TrackHeight + YExpand * 2);

        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint   = new RelativePoint(0, 1, RelativeUnit.Relative),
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
            EndPoint   = new RelativePoint(1, 0, RelativeUnit.Relative),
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

    private static void DrawSectionFill(DrawingContext ctx, LoopSection section, int index,
        double w, double dur, double trackY, byte alpha, double vertOverflow = 0, double xOffset = 0)
    {
        const double FillInset = 0.5;
        var baseColor = SectionPalette[index % SectionPalette.Length];
        var xStart = xOffset + TimeToX(section.StartTime!.Value, w, dur);
        var xEnd   = xOffset + TimeToX(section.EndTime!.Value,   w, dur);
        if (xEnd < xStart + 1) xEnd = xStart + 1;
        ctx.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)),
            null,
            new Rect(xStart + FillInset, trackY - vertOverflow, Math.Max(0, xEnd - xStart - FillInset * 2), TrackHeight + vertOverflow * 2));
    }

    private static void DrawMarker(DrawingContext ctx, double x, double top, 
        double height, double trackCY, Color color, bool isStartMarker, double widthOverride = MarkerWidth)
    {
        var brush  = new SolidColorBrush(color);
        var halfW  = widthOverride / 2;
        var bottom = top + height;
        const double TipDepth = 3.0;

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

    private TimeSpan XToTime(double x)
    {
        var tw = Bounds.Width - TrackPadX * 2;
        return TimeSpan.FromSeconds(Math.Clamp((x - TrackPadX) / tw, 0, 1) * Duration.TotalSeconds);
    }

    // --- Pointer events ---

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isScrubbing) return;
        var tw = Bounds.Width - TrackPadX * 2;
        _displayFraction = Math.Clamp((e.GetPosition(this).X - TrackPadX) / tw, 0, 1);
        _previewFraction = _displayFraction;
        ResetPreviewClearTimer();
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        var pos = e.GetPosition(this);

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

        var tw = Bounds.Width - TrackPadX * 2;
        _isScrubbing     = true;
        _displayFraction = Math.Clamp((pos.X - TrackPadX) / tw, 0, 1);
        _previewFraction = _displayFraction;
        ResetPreviewClearTimer();
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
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
