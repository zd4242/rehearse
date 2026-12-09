using System.Collections.Specialized;
using System.Diagnostics;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Rehearse.Core.Input;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Vertical rolodex of tablature pages, stacked the way sheet music reads. Navigating by page
/// centres the selected page with its neighbours peeking above and below, while dragging lets the
/// strip rest anywhere — including between two pages. Zoomed in, the strip also scrolls and pans
/// freely like a document.
/// </summary>
public class TablatureCarouselControl : Control
{
    public record ReorderEventArgs(int OldIndex, int NewIndex);
    public record PagePointEventArgs(int PageIndex, double NormalizedX, double NormalizedY, Point ViewportPoint);

    // --- Styled Properties ---
    public static readonly StyledProperty<IEnumerable<TablatureImage>?> ItemsSourceProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, IEnumerable<TablatureImage>?>(nameof(ItemsSource));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, int>(
            nameof(SelectedIndex), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsReorderEnabledProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, bool>(nameof(IsReorderEnabled));

    public static readonly StyledProperty<IBrush?> PageBackgroundProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, IBrush?>(nameof(PageBackground));

    public static readonly StyledProperty<IBrush?> PageBorderBrushProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, IBrush?>(nameof(PageBorderBrush));

    public static readonly StyledProperty<TablaturePlaybackOverlay?> PlaybackOverlayProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, TablaturePlaybackOverlay?>(nameof(PlaybackOverlay));

    public static readonly StyledProperty<bool> ShowActiveLineHighlightProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, bool>(nameof(ShowActiveLineHighlight), true);

    public static readonly StyledProperty<bool> ShowPlayheadProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, bool>(nameof(ShowPlayhead), true);

    public static readonly StyledProperty<bool> IsFollowingPlaybackProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, bool>(nameof(IsFollowingPlayback));

    public static readonly StyledProperty<IBrush?> PlayheadAccentBrushProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, IBrush?>(nameof(PlayheadAccentBrush));

    /// <summary>
    /// How much of the control's height the centred page may fill. The rest is what the
    /// neighbouring pages peek through, so this is the knob for trading page size against peek.
    /// </summary>
    public static readonly StyledProperty<double> PageHeightRatioProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, double>(nameof(PageHeightRatio), 0.74);

    /// <summary>Scale applied to every page on top of fitting it to the viewport.</summary>
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, double>(
            nameof(Zoom), TablatureZoom.Min, defaultBindingMode: BindingMode.TwoWay,
            coerce: (_, zoom) => TablatureZoom.Clamp(zoom));

    public IEnumerable<TablatureImage>? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public int SelectedIndex
    {
        get => GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public bool IsReorderEnabled
    {
        get => GetValue(IsReorderEnabledProperty);
        set => SetValue(IsReorderEnabledProperty, value);
    }

    public IBrush? PageBackground
    {
        get => GetValue(PageBackgroundProperty);
        set => SetValue(PageBackgroundProperty, value);
    }

    public IBrush? PageBorderBrush
    {
        get => GetValue(PageBorderBrushProperty);
        set => SetValue(PageBorderBrushProperty, value);
    }

    public double PageHeightRatio
    {
        get => GetValue(PageHeightRatioProperty);
        set => SetValue(PageHeightRatioProperty, value);
    }

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public TablaturePlaybackOverlay? PlaybackOverlay
    {
        get => GetValue(PlaybackOverlayProperty);
        set => SetValue(PlaybackOverlayProperty, value);
    }

    public bool ShowActiveLineHighlight
    {
        get => GetValue(ShowActiveLineHighlightProperty);
        set => SetValue(ShowActiveLineHighlightProperty, value);
    }

    public bool ShowPlayhead
    {
        get => GetValue(ShowPlayheadProperty);
        set => SetValue(ShowPlayheadProperty, value);
    }

    public bool IsFollowingPlayback
    {
        get => GetValue(IsFollowingPlaybackProperty);
        set => SetValue(IsFollowingPlaybackProperty, value);
    }

    public IBrush? PlayheadAccentBrush
    {
        get => GetValue(PlayheadAccentBrushProperty);
        set => SetValue(PlayheadAccentBrushProperty, value);
    }

    // --- Events ---
    public event EventHandler<ReorderEventArgs>? ReorderRequested;
    public event EventHandler? UserScrolledManually;
    public event EventHandler<PagePointEventArgs>? PageDoubleClicked;

    // --- Layout constants ---
    private const double _horizontalPadding = 16;
    private const double _pageGap = 14;
    private const double _pageCornerRadius = 4;
    private const double _pageBorderThickness = 1;

    // Pages drawn either side of the centre. Doubles as the reorder reach, so a page can only
    // be dropped somewhere the user can actually see.
    private const int _renderWindow = 2;

    // --- Motion constants ---
    private const double _easeTimeConstantMs = 70;
    private const double _followEaseTimeConstantMs = 140;
    private const double _firstFrameMs = 16;
    private const double _maxFrameStepMs = 64; // Clamp after a stall so the ease steps, not jumps
    private const double _settlePixels = 0.5;
    private const double _dragThreshold = 4.0;
    private const double _catchCoastThresholdPixels = 4.0;
    private const double _wheelStepViewportFraction = 0.2;

    // --- Cursors ---
    private static readonly Cursor _defaultCursor = new(StandardCursorType.Hand);

    // --- State ---
    private readonly List<TablatureImage> _items = [];
    private INotifyCollectionChanged? _itemsCollection;

    // Pages keep their natural aspect, so each one has its own height and the strip is laid out
    // cumulatively rather than on a fixed pitch.
    private readonly List<Size> _pageSizes = [];
    private readonly List<double> _pageCentres = [];
    private Size _layoutBounds;
    private bool _layoutDirty = true;

    // Scroll limits in page units. Pages that fit are bounded by their centres; a page taller
    // than the viewport extends the range so its top and bottom edges can be reached.
    private double _minOffset;
    private double _maxOffset;
    private double _maxPanX;

    private double _displayOffset;
    private double _targetOffset;
    private double _displayPanX;
    private double _targetPanX;
    private double _activeEaseTimeConstantMs = _easeTimeConstantMs;
    private bool _frameRequested;
    private bool _hasLastFrame;
    private TimeSpan _lastFrameTime;

    private bool _suppressSelectionSync;
    private Point? _zoomAnchor;

    private bool _isPointerDown;
    private bool _isDragging;
    private bool _isCoasting;
    private bool _caughtCoast;
    private Point _pressPoint;
    private double _pressContentY;
    private double _pressPanX;
    private readonly TablatureDragMomentum _dragMomentum = new();

    private bool _isAutoScrolling;
    private Point _autoScrollOrigin;
    private Point _autoScrollPointer;

    private int _reorderSourceIndex = -1;
    private int _reorderHoverIndex = -1;
    private double _reorderPressCentreY;
    private double _reorderDeltaY;

    private readonly List<(Rect Bounds, int Index)> _itemHits = [];

    private int LastIndex => _items.Count - 1;
    private bool IsReordering => _reorderSourceIndex >= 0;
    private Point ViewportCentre => new(Bounds.Width / 2, Bounds.Height / 2);
    private double WheelStepPixels => Bounds.Height * _wheelStepViewportFraction;
    private static double NowMs => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    static TablatureCarouselControl()
    {
        AffectsRender<TablatureCarouselControl>(
            ItemsSourceProperty, IsReorderEnabledProperty,
            PageBackgroundProperty, PageBorderBrushProperty, PageHeightRatioProperty,
            PlaybackOverlayProperty, ShowActiveLineHighlightProperty, ShowPlayheadProperty,
            PlayheadAccentBrushProperty);

        FocusableProperty.OverrideDefaultValue<TablatureCarouselControl>(false);
        ClipToBoundsProperty.OverrideDefaultValue<TablatureCarouselControl>(true);
        CursorProperty.OverrideDefaultValue<TablatureCarouselControl>(_defaultCursor);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemsSourceProperty)
        {
            AttachItems(change.GetNewValue<IEnumerable<TablatureImage>?>());
            return;
        }

        if (change.Property == PageHeightRatioProperty)
        {
            _layoutDirty = true;
            return;
        }

        if (change.Property == ZoomProperty)
        {
            var (oldZoom, newZoom) = change.GetOldAndNewValue<double>();
            RescaleAround(_zoomAnchor ?? ViewportCentre, newZoom / oldZoom);
            return;
        }

        if (change.Property == PlaybackOverlayProperty || change.Property == ShowPlayheadProperty)
        {
            if (ShouldAnimatePlayhead)
                RequestFrame();
            else
                InvalidateVisual();

            return;
        }

        if (change.Property == SelectedIndexProperty && !_suppressSelectionSync)
        {
            EnsureLayout();
            AnimateTo(RestingOffsetFor(change.GetNewValue<int>()));
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // A glide interrupted by detaching picks up again now there is a render loop to drive it.
        EnsureLayout();
        if (!IsSettled || ShouldAnimatePlayhead)
            RequestFrame();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        _hasLastFrame = false;
        _isCoasting = false;
        _dragMomentum.Clear();
        StopAutoScroll();
    }

    // --- Item collection management ---

    private void AttachItems(IEnumerable<TablatureImage>? items)
    {
        if (_itemsCollection != null)
            _itemsCollection.CollectionChanged -= OnItemsCollectionChanged;

        _itemsCollection = items as INotifyCollectionChanged;

        if (_itemsCollection != null)
            _itemsCollection.CollectionChanged += OnItemsCollectionChanged;

        RefreshItems();
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshItems();

    private void RefreshItems()
    {
        _items.Clear();

        if (ItemsSource != null)
            _items.AddRange(ItemsSource);

        // A page added, deleted or reordered mid-glide invalidates both the strip layout and
        // the offset, which can be left pointing past the end. Laying out again re-clamps it.
        _layoutDirty = true;
        _isCoasting = false;
        CancelReorder();
        if (_items.Count == 0)
            StopAutoScroll();
        EnsureLayout();
        InvalidateVisual();
    }

    private double ClampToRange(double offset) => Math.Clamp(offset, _minOffset, _maxOffset);

    private double ClampPanX(double panX) => Math.Clamp(panX, -_maxPanX, _maxPanX);

    // --- Strip layout ---

    /// <summary>
    /// Sizes every page to fit the viewport, scaled by <see cref="Zoom"/>, and stacks them into
    /// one content-space column. Pages render at their natural scale, so what shows above and
    /// below the centred page is the real bottom of the previous page and top of the next.
    /// </summary>
    private void EnsureLayout()
    {
        if (!_layoutDirty && _layoutBounds == Bounds.Size)
            return;

        _layoutBounds = Bounds.Size;
        _layoutDirty = false;
        _pageSizes.Clear();
        _pageCentres.Clear();

        var availableWidth = Math.Max(0, Bounds.Width - _horizontalPadding * 2);
        var box = new Size(availableWidth * Zoom, Math.Max(0, Bounds.Height * PageHeightRatio) * Zoom);

        var cursor = 0.0;
        var widest = 0.0;

        foreach (var item in _items)
        {
            var size = FitUniform(item.Image.Size, box);
            _pageSizes.Add(size);
            _pageCentres.Add(cursor + size.Height / 2);
            cursor += size.Height + _pageGap;
            widest = Math.Max(widest, size.Width);
        }

        _maxPanX = Math.Max(0, (widest - availableWidth) / 2);

        if (_pageCentres.Count > 0)
        {
            _minOffset = OffsetForContentY(RestingContentY(0));
            _maxOffset = OffsetForContentY(Math.Max(_pageCentres[LastIndex], PageBottom(LastIndex) - Bounds.Height / 2 + _pageGap));
        }
        else
        {
            _minOffset = 0;
            _maxOffset = 0;
        }

        _displayOffset = ClampToRange(_displayOffset);
        _targetOffset = ClampToRange(_targetOffset);
        _displayPanX = ClampPanX(_displayPanX);
        _targetPanX = ClampPanX(_targetPanX);
    }

    private double PageTop(int index) => _pageCentres[index] - _pageSizes[index].Height / 2;

    private double PageBottom(int index) => _pageCentres[index] + _pageSizes[index].Height / 2;

    /// <summary>
    /// Where the viewport centre rests when a page is navigated to: on the page's centre when it
    /// fits, otherwise far enough down that the page's top edge sits just inside the viewport.
    /// </summary>
    private double RestingContentY(int index) =>
        Math.Min(_pageCentres[index], PageTop(index) + Bounds.Height / 2 - _pageGap);

    private double RestingOffsetFor(int index)
    {
        if (_pageCentres.Count == 0)
            return 0;

        return ClampToRange(OffsetForContentY(RestingContentY(Math.Clamp(index, 0, LastIndex))));
    }

    /// <summary>The page under a content-space line, splitting each gap between its two pages.</summary>
    private int PageIndexAt(double contentY)
    {
        for (var i = 0; i < LastIndex; i++)
        {
            if (contentY < PageBottom(i) + _pageGap / 2)
                return i;
        }

        return Math.Max(0, LastIndex);
    }

    /// <summary>
    /// Content-space position of a whole or fractional offset between page centres. Offsets
    /// beyond either end extend past the end page by its own pitch, which is how a page taller
    /// than the viewport has its outer edge reached.
    /// </summary>
    private double ContentYFor(double offset)
    {
        if (_pageCentres.Count == 0)
            return 0;

        if (offset <= 0)
            return _pageCentres[0] + offset * EndPitch(0);

        if (offset >= LastIndex)
            return _pageCentres[LastIndex] + (offset - LastIndex) * EndPitch(LastIndex);

        var lower = (int)Math.Floor(offset);

        return _pageCentres[lower] + (_pageCentres[lower + 1] - _pageCentres[lower]) * (offset - lower);
    }

    /// <summary>Inverse of <see cref="ContentYFor"/>.</summary>
    private double OffsetForContentY(double contentY)
    {
        if (_pageCentres.Count == 0)
            return 0;

        if (contentY <= _pageCentres[0])
            return (contentY - _pageCentres[0]) / EndPitch(0);

        if (contentY >= _pageCentres[LastIndex])
            return LastIndex + (contentY - _pageCentres[LastIndex]) / EndPitch(LastIndex);

        var lower = 0;
        while (_pageCentres[lower + 1] < contentY)
        {
            lower++;
        }

        return lower + (contentY - _pageCentres[lower]) / (_pageCentres[lower + 1] - _pageCentres[lower]);
    }

    private double EndPitch(int index) => Math.Max(1, _pageSizes[index].Height + _pageGap);

    /// <summary>
    /// Pixels between the centred page and its neighbour. Pages vary in height, so this is the
    /// local scale used to turn a drag distance into a number of pages.
    /// </summary>
    private double Pitch
    {
        get
        {
            if (_pageCentres.Count < 2)
                return Math.Max(1, Bounds.Height * PageHeightRatio * Zoom + _pageGap);

            var index = PageIndexAt(ContentYFor(_displayOffset));
            var neighbour = index > 0 ? index - 1 : index + 1;

            return Math.Max(1, Math.Abs(_pageCentres[index] - _pageCentres[neighbour]));
        }
    }

    // --- Zoom ---

    /// <summary>
    /// Relays the strip out at a new zoom while keeping the point under <paramref name="anchor"/>
    /// fixed. Only the pages scale (the gaps between them don't), so the anchor is held as a
    /// position within its page rather than as a content-space coordinate.
    /// </summary>
    private void RescaleAround(Point anchor, double scale)
    {
        if (_layoutDirty || _layoutBounds != Bounds.Size || _pageCentres.Count == 0)
        {
            _layoutDirty = true;
            InvalidateVisual();
            return;
        }

        var fromCentre = anchor - ViewportCentre;
        var anchorY = ContentYFor(_displayOffset) + fromCentre.Y;
        var page = PageIndexAt(anchorY);
        var fractionDown = (anchorY - PageTop(page)) / Math.Max(1, _pageSizes[page].Height);

        _layoutDirty = true;
        EnsureLayout();

        var newAnchorY = PageTop(page) + fractionDown * _pageSizes[page].Height;

        _displayOffset = _targetOffset = ClampToRange(OffsetForContentY(newAnchorY - fromCentre.Y));
        _displayPanX = _targetPanX = ClampPanX(fromCentre.X - (fromCentre.X - _displayPanX) * scale);
        _isCoasting = false;

        PublishSelection(_targetOffset);
        InvalidateVisual();
    }

    private bool ZoomByWheelDelta(double delta, Point anchor)
    {
        if (delta == 0)
            return false;

        _zoomAnchor = anchor;

        try
        {
            Zoom = TablatureZoom.ByWheelDelta(Zoom, delta);
        }
        finally
        {
            _zoomAnchor = null;
        }

        return true;
    }

    // --- Motion ---

    private double RemainingVerticalPixels => Math.Abs(ContentYFor(_targetOffset) - ContentYFor(_displayOffset));

    private double RemainingHorizontalPixels => Math.Abs(_targetPanX - _displayPanX);

    /// <summary>
    /// Settle in screen pixels rather than page units. The exponential's tail is asymptotic, so
    /// a threshold in pages keeps redrawing sub-pixel movement for hundreds of milliseconds.
    /// </summary>
    private bool IsSettled =>
        RemainingVerticalPixels < _settlePixels &&
        RemainingHorizontalPixels < _settlePixels;

    private bool IsVisiblyCoasting =>
        _isCoasting &&
        (RemainingVerticalPixels >= _catchCoastThresholdPixels ||
         RemainingHorizontalPixels >= _catchCoastThresholdPixels);

    private Vector CurrentAutoScrollVelocity =>
        TablatureAutoScroll.ComputeVelocityPxPerSecond(_autoScrollOrigin, _autoScrollPointer, _maxPanX > 0);

    private bool ShouldAnimatePlayhead =>
        ShowPlayhead && PlaybackOverlay is { IsPlaying: true } && Bounds.Height > 0;

    private bool ShouldContinueFrames =>
        _isAutoScrolling
            ? CurrentAutoScrollVelocity != default
            : !IsSettled || ShouldAnimatePlayhead;

    private void AnimateTo(double offset, double? easeTimeConstantMs = null)
    {
        _isCoasting = false;
        _activeEaseTimeConstantMs = easeTimeConstantMs ?? _easeTimeConstantMs;
        _targetOffset = ClampToRange(offset);
        RequestFrame();
    }

    /// <summary>
    /// Smoothly scrolls the strip if the active tablature line leaves the upper-third lookahead
    /// safe zone (or immediately aligns it when <paramref name="forceAlign"/> is true).
    /// </summary>
    public void ScrollToLineIfNeeded(
        int pageIndex,
        double normalizedTopY,
        double normalizedBottomY,
        bool forceAlign,
        bool isJump = false)
    {
        if (pageIndex < 0 || pageIndex >= _items.Count || Bounds.Height <= 0 || _isDragging || _isAutoScrolling || IsReordering)
            return;

        EnsureLayout();
        if (pageIndex >= _pageSizes.Count)
            return;

        var pageTop = PageTop(pageIndex);
        var pageHeight = _pageSizes[pageIndex].Height;
        var lineTopY = pageTop + Math.Clamp(normalizedTopY, 0.0, 1.0) * pageHeight;
        var lineBottomY = pageTop + Math.Clamp(normalizedBottomY, 0.0, 1.0) * pageHeight;

        var targetContentY = TablatureFollowScrollMath.ComputeTargetContentY(
            Bounds.Height,
            ContentYFor(_targetOffset),
            lineTopY,
            lineBottomY,
            forceAlign);

        if (targetContentY is not { } desiredY)
            return;

        var targetOffset = ClampToRange(OffsetForContentY(desiredY));
        PublishSelection(targetOffset);
        AnimateTo(targetOffset, isJump ? _easeTimeConstantMs : _followEaseTimeConstantMs);
    }

    public bool TryHitTestPagePoint(Point viewportPoint, out int pageIndex, out double normalizedX, out double normalizedY)
    {
        pageIndex = -1;
        normalizedX = 0;
        normalizedY = 0;

        for (var i = _itemHits.Count - 1; i >= 0; i--)
        {
            var (rect, idx) = _itemHits[i];
            if (!rect.Contains(viewportPoint) || rect.Width <= 0 || rect.Height <= 0)
                continue;

            pageIndex = idx;
            normalizedX = Math.Clamp((viewportPoint.X - rect.Left) / rect.Width, 0.0, 1.0);
            normalizedY = Math.Clamp((viewportPoint.Y - rect.Top) / rect.Height, 0.0, 1.0);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Queues exactly one render-loop callback. Everything that moves the strip routes through
    /// here rather than invalidating directly: input can far outpace the display (a 1kHz mouse
    /// fires ~16 times per frame), and this collapses each burst into a single redraw.
    /// </summary>
    private void RequestFrame()
    {
        if (_frameRequested)
            return;

        if (TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            // No render loop to drive the ease, so land on the target rather than stall there.
            _displayOffset = _targetOffset;
            _displayPanX = _targetPanX;
            _isCoasting = false;
            InvalidateVisual();
            return;
        }

        _frameRequested = true;
        topLevel.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan frameTime)
    {
        _frameRequested = false;
        EnsureLayout();

        // The render loop hands us its own frame timestamp, so the ease advances by the time the
        // compositor actually spent rather than by what a timer guessed it would be.
        var elapsedMs = _hasLastFrame
            ? Math.Clamp((frameTime - _lastFrameTime).TotalMilliseconds, 0, _maxFrameStepMs)
            : _firstFrameMs;

        _lastFrameTime = frameTime;
        _hasLastFrame = true;

        if (_isAutoScrolling)
        {
            AdvanceAutoScroll(elapsedMs);
        }
        else if (!_isDragging || IsReordering)
        {
            // While scrubbing, the pointer owns the offset outright; there is nothing to ease.
            AdvanceEase(elapsedMs);
        }

        InvalidateVisual();

        // A drag holds its target at the live offset, so it settles immediately here and the
        // next pointer move asks for the next frame. Only an easing glide or active autoscroll drives itself.
        if (ShouldContinueFrames)
        {
            RequestFrame();
            return;
        }

        _isCoasting = false;
        _hasLastFrame = false;
    }

    private void AdvanceEase(double elapsedMs)
    {
        var wasCoasting = _isCoasting;

        if (!IsSettled)
        {
            // Exponential ease: frame-rate independent, and settles without overshooting.
            var progress = 1 - Math.Exp(-elapsedMs / _activeEaseTimeConstantMs);
            _displayOffset += (_targetOffset - _displayOffset) * progress;
            _displayPanX += (_targetPanX - _displayPanX) * progress;
        }

        if (IsSettled)
        {
            _displayOffset = _targetOffset;
            _displayPanX = _targetPanX;
            _isCoasting = false;
        }

        if (wasCoasting)
            PublishSelection(_displayOffset);
    }

    private void AdvanceAutoScroll(double elapsedMs)
    {
        var velocity = CurrentAutoScrollVelocity;
        if (velocity == default)
            return;

        var elapsedSeconds = elapsedMs / 1000.0;
        _displayOffset = _targetOffset = ClampToRange(
            OffsetForContentY(ContentYFor(_displayOffset) + velocity.Y * elapsedSeconds));
        _displayPanX = _targetPanX = ClampPanX(_displayPanX - velocity.X * elapsedSeconds);
        PublishSelection(_displayOffset);
    }

    private void PublishSelection(double offset)
    {
        var index = PageIndexAt(ContentYFor(offset));
        if (index == SelectedIndex)
            return;

        _suppressSelectionSync = true;
        SelectedIndex = index;
        _suppressSelectionSync = false;
    }

    // --- Pointer events ---

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (HandleWheel(e.Delta, e.KeyModifiers, e.GetPosition(this)))
            e.Handled = true;
    }

    /// <summary>
    /// Applies wheel input, returning whether it did anything: vertical wheel zooms around the
    /// cursor (or viewport centre when forwarded from elsewhere in the tab), while horizontal
    /// wheel or Shift+wheel pans sideways when zoomed past the viewport's width.
    /// </summary>
    public bool HandleWheel(Vector delta, KeyModifiers modifiers, Point? zoomAnchor = null)
    {
        if (_items.Count == 0 || IsReordering || _isAutoScrolling)
            return false;

        EnsureLayout();

        // Mice without a tilt wheel scroll sideways with Shift held.
        if (modifiers.HasFlag(KeyModifiers.Shift) && delta.X == 0)
            return PanByWheelDelta(delta.Y);

        var panned = PanByWheelDelta(delta.X);
        var zoomed = ZoomByWheelDelta(delta.Y, zoomAnchor ?? ViewportCentre);

        return panned || zoomed;
    }

    private bool PanByWheelDelta(double delta)
    {
        if (delta == 0 || _maxPanX <= 0)
            return false;

        _isCoasting = false;
        _targetPanX = ClampPanX(_targetPanX + delta * WheelStepPixels);
        RequestFrame();

        return true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (_items.Count == 0)
            return;

        var properties = e.GetCurrentPoint(this).Properties;

        if (properties.IsMiddleButtonPressed)
        {
            if (_isPointerDown || _isAutoScrolling)
                return;

            EnsureLayout();
            BeginAutoScroll(e.GetPosition(this), e.Pointer);
            e.Handled = true;
            return;
        }

        if (!properties.IsLeftButtonPressed || _isAutoScrolling || _isPointerDown)
            return;

        EnsureLayout();

        var pressPos = e.GetPosition(this);
        if (e.ClickCount == 2 && !IsReorderEnabled && TryHitTestPagePoint(pressPos, out var dblPageIdx, out var dblNormX, out var dblNormY))
        {
            PageDoubleClicked?.Invoke(this, new PagePointEventArgs(dblPageIdx, dblNormX, dblNormY, pressPos));
            e.Handled = true;
            return;
        }

        _caughtCoast = IsVisiblyCoasting;
        if (_isCoasting)
        {
            _targetOffset = _displayOffset;
            _targetPanX = _displayPanX;
            _isCoasting = false;
            PublishSelection(_displayOffset);
        }

        _isPointerDown = true;
        _isDragging = false;
        _pressPoint = e.GetPosition(this);
        _pressContentY = ContentYFor(_displayOffset);
        _pressPanX = _displayPanX;
        _dragMomentum.Reset(_pressPoint, NowMs);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (_isAutoScrolling)
        {
            EnsureLayout();
            _autoScrollPointer = e.GetPosition(this);
            RequestFrame();
            return;
        }

        if (!_isPointerDown)
            return;

        EnsureLayout();

        var position = e.GetPosition(this);
        var delta = position - _pressPoint;

        if (!_isDragging)
        {
            // Sideways movement only counts once there is somewhere to pan to, so a slightly
            // shaky click on an unzoomed page still lands as a click.
            var panDistance = _maxPanX > 0 ? Math.Abs(delta.X) : 0;
            if (Math.Abs(delta.Y) < _dragThreshold && panDistance < _dragThreshold)
                return;

            _isDragging = true;

            if (IsReorderEnabled)
                BeginReorder();
            else if (IsFollowingPlayback)
                UserScrolledManually?.Invoke(this, EventArgs.Empty);
        }

        if (IsReordering)
        {
            _reorderDeltaY = delta.Y;

            // The strip stays put while a page is carried, so the drop target is measured from
            // the page's own slot and can only land somewhere that is still on screen.
            _reorderHoverIndex = Math.Clamp(
                _reorderSourceIndex + (int)Math.Round(delta.Y / Pitch),
                Math.Max(0, _reorderSourceIndex - _renderWindow),
                Math.Min(LastIndex, _reorderSourceIndex + _renderWindow));
        }
        else
        {
            _dragMomentum.Record(position, NowMs);
            _displayOffset = _targetOffset = ClampToRange(OffsetForContentY(_pressContentY - delta.Y));
            _displayPanX = _targetPanX = ClampPanX(_pressPanX + delta.X);
            PublishSelection(_displayOffset);
        }

        RequestFrame();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_isAutoScrolling)
        {
            if (!e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed)
            {
                StopAutoScroll(e.Pointer);
                e.Handled = true;
            }

            return;
        }

        if (!_isPointerDown)
            return;

        EnsureLayout();

        // Releasing capture raises PointerCaptureLost synchronously, so the gesture has to be
        // read and torn down before that call or the drop is lost.
        var releasePoint = e.GetPosition(this);
        var wasDragging = _isDragging;
        var caughtCoast = _caughtCoast;
        var reorderSource = _reorderSourceIndex;
        var reorderTarget = _reorderHoverIndex;

        _isPointerDown = false;
        _isDragging = false;
        _caughtCoast = false;
        CancelReorder();
        e.Pointer.Capture(null);

        if (reorderSource >= 0)
        {
            _dragMomentum.Clear();

            if (reorderTarget != reorderSource)
                ReorderRequested?.Invoke(this, new ReorderEventArgs(reorderSource, reorderTarget));

            InvalidateVisual();
            return;
        }

        if (wasDragging)
        {
            var coast = _dragMomentum.ProjectCoast(releasePoint, NowMs, _easeTimeConstantMs);
            _dragMomentum.Clear();

            _targetOffset = ClampToRange(OffsetForContentY(ContentYFor(_displayOffset) - coast.Y));
            _targetPanX = ClampPanX(_displayPanX + coast.X);

            if (!IsSettled)
            {
                _isCoasting = true;
                RequestFrame();
            }

            return;
        }

        _dragMomentum.Clear();

        if (caughtCoast)
            return;

        // A press that never became a drag is a click: bring whichever page was hit to rest.
        var clickedIndex = HitTestIndex(releasePoint);
        if (clickedIndex < 0)
            return;

        if (IsFollowingPlayback && clickedIndex != SelectedIndex)
            UserScrolledManually?.Invoke(this, EventArgs.Empty);

        var targetOffset = RestingOffsetFor(clickedIndex);
        PublishSelection(targetOffset);
        AnimateTo(targetOffset);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        if (_isAutoScrolling)
        {
            StopAutoScroll();
            return;
        }

        // A normal release resolves itself in OnPointerReleased; this only handles capture
        // being taken away mid-gesture, which abandons the drag.
        if (!_isPointerDown)
            return;

        _isPointerDown = false;
        _isDragging = false;
        _caughtCoast = false;
        _dragMomentum.Clear();
        CancelReorder();
        EnsureLayout();

        InvalidateVisual();
    }

    private void BeginAutoScroll(Point origin, IPointer pointer)
    {
        if (IsFollowingPlayback)
            UserScrolledManually?.Invoke(this, EventArgs.Empty);

        _targetOffset = _displayOffset;
        _targetPanX = _displayPanX;
        _isCoasting = false;
        _isAutoScrolling = true;
        _autoScrollOrigin = origin;
        _autoScrollPointer = origin;
        Cursor = AutoScrollIndicator.CursorForAxes(_maxPanX > 0, allowVertical: true);
        pointer.Capture(this);
        InvalidateVisual();
    }

    private void StopAutoScroll(IPointer? pointer = null)
    {
        if (!_isAutoScrolling)
            return;

        _isAutoScrolling = false;
        Cursor = _defaultCursor;
        pointer?.Capture(null);
        InvalidateVisual();
    }

    private void BeginReorder()
    {
        // Freeze the strip: while a page is carried, only that page moves. Leaving a glide
        // running would slide the row out from under the drop target.
        _targetOffset = _displayOffset;
        _targetPanX = _displayPanX;

        _reorderSourceIndex = PageIndexAt(ContentYFor(_displayOffset));
        _reorderHoverIndex = _reorderSourceIndex;
        _reorderPressCentreY = SlotCentreY(_reorderSourceIndex);
        _reorderDeltaY = 0;
    }

    private void CancelReorder()
    {
        _reorderSourceIndex = -1;
        _reorderHoverIndex = -1;
        _reorderDeltaY = 0;
    }

    private int HitTestIndex(Point point)
    {
        // Pages are recorded furthest-first, so walking backwards finds the topmost one.
        for (var i = _itemHits.Count - 1; i >= 0; i--)
        {
            if (_itemHits[i].Bounds.Contains(point))
                return _itemHits[i].Index;
        }

        return -1;
    }

    // --- Rendering ---

    public override void Render(DrawingContext ctx)
    {
        _itemHits.Clear();

        if (Bounds.Width <= 0 || Bounds.Height <= 0 || _items.Count == 0)
            return;

        EnsureLayout();

        // Pages are letterboxed, so without this only the drawn pixels would hit-test and the
        // wheel, drag and click would all die in the margins around them.
        ctx.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

        var first = Math.Max(0, (int)Math.Floor(_displayOffset) - _renderWindow);
        var last = Math.Min(LastIndex, (int)Math.Ceiling(_displayOffset) + _renderWindow);

        var borderPen = PageBorderBrush != null ? new Pen(PageBorderBrush, _pageBorderThickness) : null;

        // Painter's order: furthest page first, so the centred one stays on top of anything it
        // overlaps while the strip shifts during a reorder.
        var visible = Enumerable.Range(first, last - first + 1)
            .Where(index => index != _reorderSourceIndex)
            .Select(index => (Index: index, Slot: SlotFor(index)))
            .OrderByDescending(page => Math.Abs(page.Slot - _displayOffset));

        foreach (var (index, slot) in visible)
        {
            DrawPage(ctx, borderPen, index, SlotCentreY(slot));
        }

        if (IsReordering)
            DrawPage(ctx, borderPen, _reorderSourceIndex, _reorderPressCentreY + _reorderDeltaY, isCarried: true);

        if (_isAutoScrolling)
            AutoScrollIndicator.Draw(ctx, _autoScrollOrigin, _maxPanX > 0);
    }

    /// <summary>
    /// The slot a page occupies. While a page is being carried, the pages it has passed shift
    /// over by one to open a gap at the drop target.
    /// </summary>
    private int SlotFor(int index)
    {
        if (!IsReordering)
            return index;

        if (_reorderHoverIndex > _reorderSourceIndex && index > _reorderSourceIndex && index <= _reorderHoverIndex)
            return index - 1;

        if (_reorderHoverIndex < _reorderSourceIndex && index >= _reorderHoverIndex && index < _reorderSourceIndex)
            return index + 1;

        return index;
    }

    private double SlotCentreY(int slot) =>
        Bounds.Height / 2 + (_pageCentres[slot] - ContentYFor(_displayOffset));

    private void DrawPage(DrawingContext ctx, IPen? borderPen, int index, double centreY, bool isCarried = false)
    {
        var size = _pageSizes[index];

        var pageRect = new Rect(
            (Bounds.Width - size.Width) / 2 + _displayPanX,
            centreY - size.Height / 2,
            size.Width,
            size.Height);

        if (pageRect.Bottom < 0 || pageRect.Top > Bounds.Height)
            return;

        var opacity = TablatureZoom.PageOpacity(pageRect, Bounds.Height, Zoom, isCarried);
        var image = _items[index].Image;

        using (ctx.PushOpacity(opacity))
        {
            ctx.DrawRectangle(PageBackground, borderPen, pageRect.Inflate(_pageBorderThickness / 2),
                _pageCornerRadius, _pageCornerRadius);
            ctx.DrawImage(image, pageRect);

            if (!isCarried && PlaybackOverlay is { } overlay && overlay.PageIndex == index)
                DrawPlaybackOverlay(ctx, pageRect, overlay);
        }

        _itemHits.Add((pageRect, index));
    }

    private void DrawPlaybackOverlay(DrawingContext ctx, Rect pageRect, TablaturePlaybackOverlay overlay)
    {
        if (!ShowActiveLineHighlight && !ShowPlayhead)
            return;

        var lineTop = pageRect.Top + overlay.NormalizedTopY * pageRect.Height;
        var lineBottom = pageRect.Top + overlay.NormalizedBottomY * pageRect.Height;
        var lineHeight = Math.Max(2, lineBottom - lineTop);

        var accentColor = PlayheadAccentBrush is ISolidColorBrush solid
            ? solid.Color
            : Color.Parse("#D49248");

        if (ShowActiveLineHighlight)
        {
            var bandRect = new Rect(pageRect.Left, lineTop, pageRect.Width, lineHeight);
            var fillBrush = new SolidColorBrush(Color.FromArgb(28, accentColor.R, accentColor.G, accentColor.B));
            var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(72, accentColor.R, accentColor.G, accentColor.B)), 1);
            var barBrush = new SolidColorBrush(Color.FromArgb(230, accentColor.R, accentColor.G, accentColor.B));

            ctx.DrawRectangle(fillBrush, null, bandRect);
            ctx.DrawLine(borderPen, new Point(pageRect.Left, lineTop), new Point(pageRect.Right, lineTop));
            ctx.DrawLine(borderPen, new Point(pageRect.Left, lineBottom), new Point(pageRect.Right, lineBottom));
            ctx.DrawRectangle(barBrush, null, new Rect(pageRect.Left, lineTop, 3.5, lineHeight), 1.5, 1.5);
        }

        if (ShowPlayhead)
        {
            var liveSeconds = overlay.AnchorVideoSeconds;
            if (overlay.IsPlaying && overlay.AnchorStopwatchTicks > 0)
            {
                var elapsedSec = (double)(Stopwatch.GetTimestamp() - overlay.AnchorStopwatchTicks) / Stopwatch.Frequency;
                liveSeconds += Math.Max(0, elapsedSec) * overlay.PlaybackRate;
            }

            var span = Math.Max(0.05, overlay.EffectiveEndSeconds - overlay.EffectiveStartSeconds);
            var relativeTime = Math.Clamp((liveSeconds - overlay.EffectiveStartSeconds) / span, 0.0, 1.0);
            var normX = TablatureSyncTimeline.EvaluatePlayheadNormalizedX(relativeTime, overlay.PlayheadKeyframes);

            var lineLeft = pageRect.Left + overlay.NormalizedLeftX * pageRect.Width;
            var lineRight = pageRect.Left + overlay.NormalizedRightX * pageRect.Width;
            var cursorX = lineLeft + normX * Math.Max(1, lineRight - lineLeft);

            var haloBrush = new SolidColorBrush(Color.FromArgb(46, accentColor.R, accentColor.G, accentColor.B));
            var cursorPen = new Pen(new SolidColorBrush(Color.FromArgb(240, accentColor.R, accentColor.G, accentColor.B)), 2.2);
            var capBrush = new SolidColorBrush(Color.FromArgb(245, accentColor.R, accentColor.G, accentColor.B));

            ctx.DrawRectangle(haloBrush, null, new Rect(cursorX - 5, lineTop, 10, lineHeight));
            ctx.DrawLine(cursorPen, new Point(cursorX, lineTop), new Point(cursorX, lineBottom));
            ctx.DrawRectangle(capBrush, null, new Rect(cursorX - 3.5, lineTop - 2, 7, 4), 2, 2);
        }
    }

    private static Size FitUniform(Size source, Size box)
    {
        if (source.Width <= 0 || source.Height <= 0 || box.Width <= 0 || box.Height <= 0)
            return box;

        var scale = Math.Min(box.Width / source.Width, box.Height / source.Height);

        return new Size(source.Width * scale, source.Height * scale);
    }
}
