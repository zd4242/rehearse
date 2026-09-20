using System.Collections.Specialized;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Vertical rolodex of tablature pages, stacked the way sheet music reads. The selected page
/// sits centred with the end of the previous page and the start of the next one clipped by the
/// viewport above and below it, and every input (wheel, drag, keyboard) feeds one continuous
/// scroll offset that eases toward its target instead of swapping one image for another.
/// </summary>
public class TablatureCarouselControl : Control
{
    public record ReorderEventArgs(int OldIndex, int NewIndex);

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

    /// <summary>
    /// How much of the control's height the centred page may fill. The rest is what the
    /// neighbouring pages peek through, so this is the knob for trading page size against peek.
    /// </summary>
    public static readonly StyledProperty<double> PageHeightRatioProperty =
        AvaloniaProperty.Register<TablatureCarouselControl, double>(nameof(PageHeightRatio), 0.74);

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

    // --- Events ---
    public event EventHandler<ReorderEventArgs>? ReorderRequested;

    // --- Layout constants ---
    private const double _horizontalPadding = 16;
    private const double _pageGap = 14;
    private const double _neighbourOpacity = 0.55;
    private const double _pageCornerRadius = 4;
    private const double _pageBorderThickness = 1;

    // Pages drawn either side of the centre. Doubles as the reorder reach, so a page can only
    // be dropped somewhere the user can actually see.
    private const int _renderWindow = 2;

    // --- Motion constants ---
    private const double _easeTimeConstantMs = 70;
    private const double _firstFrameMs = 16;
    private const double _maxFrameStepMs = 64; // Clamp after a stall so the ease steps, not jumps
    private const double _settlePixels = 0.5;
    private const double _dragThreshold = 4.0;
    private const int _wheelSettleMs = 140;

    // --- State ---
    private readonly List<TablatureImage> _items = [];
    private INotifyCollectionChanged? _itemsCollection;

    // Pages keep their natural aspect, so each one has its own height and the strip is laid out
    // cumulatively rather than on a fixed pitch.
    private readonly List<Size> _pageSizes = [];
    private readonly List<double> _pageCentres = [];
    private Size _layoutBounds;
    private bool _layoutDirty = true;

    private double _displayOffset;
    private double _targetOffset;
    private bool _frameRequested;
    private bool _hasLastFrame;
    private TimeSpan _lastFrameTime;
    private DispatcherTimer? _wheelSettleTimer;

    private bool _suppressSelectionSync;

    private bool _isPointerDown;
    private bool _isDragging;
    private Point _pressPoint;
    private double _pressOffset;

    private int _reorderSourceIndex = -1;
    private int _reorderHoverIndex = -1;
    private double _reorderPressCentreY;
    private double _reorderDeltaY;

    private readonly List<(Rect Bounds, int Index)> _itemHits = [];

    private int LastIndex => _items.Count - 1;
    private bool IsReordering => _reorderSourceIndex >= 0;

    static TablatureCarouselControl()
    {
        AffectsRender<TablatureCarouselControl>(
            ItemsSourceProperty, IsReorderEnabledProperty,
            PageBackgroundProperty, PageBorderBrushProperty, PageHeightRatioProperty);

        FocusableProperty.OverrideDefaultValue<TablatureCarouselControl>(false);
        ClipToBoundsProperty.OverrideDefaultValue<TablatureCarouselControl>(true);
        CursorProperty.OverrideDefaultValue<TablatureCarouselControl>(new Cursor(StandardCursorType.Hand));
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

        if (change.Property == SelectedIndexProperty && !_suppressSelectionSync)
            AnimateTo(change.GetNewValue<int>());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // A glide interrupted by detaching picks up again now there is a render loop to drive it.
        if (!IsSettled)
            RequestFrame();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);

        _wheelSettleTimer?.Stop();
        _hasLastFrame = false;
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
        // the offset, which can be left pointing past the end.
        _layoutDirty = true;
        CancelReorder();
        _displayOffset = ClampToRange(_displayOffset);
        _targetOffset = ClampToRange(_targetOffset);
        InvalidateVisual();
    }

    private double ClampToRange(double offset) => Math.Clamp(offset, 0, Math.Max(0, LastIndex));

    // --- Strip layout ---

    /// <summary>
    /// Sizes every page to fit the viewport and stacks them into one content-space column.
    /// Pages render at their natural scale, so what shows above and below the centred page is
    /// the real bottom of the previous page and top of the next.
    /// </summary>
    private void EnsureLayout()
    {
        if (!_layoutDirty && _layoutBounds == Bounds.Size)
            return;

        _layoutBounds = Bounds.Size;
        _layoutDirty = false;
        _pageSizes.Clear();
        _pageCentres.Clear();

        var box = new Size(
            Math.Max(0, Bounds.Width - _horizontalPadding * 2),
            Math.Max(0, Bounds.Height * PageHeightRatio));

        var cursor = 0.0;

        foreach (var item in _items)
        {
            var size = FitUniform(item.Image.Size, box);
            _pageSizes.Add(size);
            _pageCentres.Add(cursor + size.Height / 2);
            cursor += size.Height + _pageGap;
        }
    }

    /// <summary>Content-space position of a whole or fractional offset between page centres.</summary>
    private double ContentYFor(double offset)
    {
        if (_pageCentres.Count == 0)
            return 0;

        var lower = (int)Math.Clamp(Math.Floor(offset), 0, LastIndex);
        var upper = (int)Math.Clamp(Math.Ceiling(offset), 0, LastIndex);

        if (lower == upper)
            return _pageCentres[lower];

        return _pageCentres[lower] + (_pageCentres[upper] - _pageCentres[lower]) * (offset - lower);
    }

    /// <summary>
    /// Pixels between the centred page and its neighbour. Pages vary in height, so this is the
    /// local scale used to turn a drag distance into a number of pages.
    /// </summary>
    private double Pitch
    {
        get
        {
            if (_pageCentres.Count < 2)
                return Math.Max(1, Bounds.Height * PageHeightRatio + _pageGap);

            var index = (int)Math.Clamp(Math.Round(_displayOffset), 0, LastIndex);
            var neighbour = index > 0 ? index - 1 : index + 1;

            return Math.Max(1, Math.Abs(_pageCentres[index] - _pageCentres[neighbour]));
        }
    }

    // --- Motion ---

    /// <summary>
    /// Settle in screen pixels rather than page units. The exponential's tail is asymptotic, so
    /// a threshold in pages keeps redrawing sub-pixel movement for hundreds of milliseconds.
    /// </summary>
    private bool IsSettled => Math.Abs(_targetOffset - _displayOffset) * Pitch < _settlePixels;

    private void AnimateTo(double offset)
    {
        _targetOffset = ClampToRange(offset);
        RequestFrame();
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
            InvalidateVisual();
            return;
        }

        _frameRequested = true;
        topLevel.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan frameTime)
    {
        _frameRequested = false;

        // The render loop hands us its own frame timestamp, so the ease advances by the time the
        // compositor actually spent rather than by what a timer guessed it would be.
        var elapsedMs = _hasLastFrame
            ? Math.Clamp((frameTime - _lastFrameTime).TotalMilliseconds, 0, _maxFrameStepMs)
            : _firstFrameMs;

        _lastFrameTime = frameTime;
        _hasLastFrame = true;

        // While scrubbing, the pointer owns the offset outright; there is nothing to ease.
        if (!_isDragging || IsReordering)
            AdvanceEase(elapsedMs);

        InvalidateVisual();

        // A drag holds its target at the live offset, so it settles immediately here and the
        // next pointer move asks for the next frame. Only an easing glide drives itself.
        if (!IsSettled)
        {
            RequestFrame();
            return;
        }

        _hasLastFrame = false;
    }

    private void AdvanceEase(double elapsedMs)
    {
        if (IsSettled)
        {
            _displayOffset = _targetOffset;
            return;
        }

        // Exponential ease: frame-rate independent, and settles without overshooting.
        _displayOffset += (_targetOffset - _displayOffset) * (1 - Math.Exp(-elapsedMs / _easeTimeConstantMs));

        if (IsSettled)
            _displayOffset = _targetOffset;
    }

    private void PublishSelection(double offset)
    {
        var index = (int)ClampToRange(Math.Round(offset));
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

        if (ScrollByWheelDelta(e.Delta.Y))
            e.Handled = true;
    }

    /// <summary>
    /// Advances the strip by a wheel delta in pages, returning whether it did anything. Public
    /// so the hosting view can forward wheel input that landed anywhere else in the tab.
    /// </summary>
    public bool ScrollByWheelDelta(double delta)
    {
        if (_items.Count < 2 || IsReordering || delta == 0)
            return false;

        // Wheel down advances, as it would in any vertically scrolled document. A whole notch
        // is a whole page, but fractional trackpad deltas glide between them.
        _targetOffset = ClampToRange(_targetOffset - delta);
        PublishSelection(_targetOffset);
        RestartWheelSettleTimer();
        RequestFrame();

        return true;
    }

    private void RestartWheelSettleTimer()
    {
        _wheelSettleTimer ??= new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_wheelSettleMs)
        };

        _wheelSettleTimer.Tick -= OnWheelSettled;
        _wheelSettleTimer.Tick += OnWheelSettled;
        _wheelSettleTimer.Stop();
        _wheelSettleTimer.Start();
    }

    private void OnWheelSettled(object? sender, EventArgs e)
    {
        _wheelSettleTimer!.Stop();

        // Fractional deltas can park the glide between two pages.
        AnimateTo(Math.Round(_targetOffset));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (_items.Count == 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _isPointerDown = true;
        _isDragging = false;
        _pressPoint = e.GetPosition(this);
        _pressOffset = _displayOffset;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (!_isPointerDown)
            return;

        EnsureLayout();

        var deltaY = e.GetPosition(this).Y - _pressPoint.Y;

        if (!_isDragging)
        {
            if (Math.Abs(deltaY) < _dragThreshold)
                return;

            _isDragging = true;

            if (IsReorderEnabled)
                BeginReorder();
        }

        if (IsReordering)
        {
            _reorderDeltaY = deltaY;

            // The strip stays put while a page is carried, so the drop target is measured from
            // the page's own slot and can only land somewhere that is still on screen.
            _reorderHoverIndex = Math.Clamp(
                _reorderSourceIndex + (int)Math.Round(deltaY / Pitch),
                Math.Max(0, _reorderSourceIndex - _renderWindow),
                Math.Min(LastIndex, _reorderSourceIndex + _renderWindow));
        }
        else
        {
            _displayOffset = ClampToRange(_pressOffset - deltaY / Pitch);
            _targetOffset = _displayOffset;
            PublishSelection(_displayOffset);
        }

        RequestFrame();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (!_isPointerDown)
            return;

        // Releasing capture raises PointerCaptureLost synchronously, so the gesture has to be
        // read and torn down before that call or the drop is lost.
        var releasePoint = e.GetPosition(this);
        var wasDragging = _isDragging;
        var reorderSource = _reorderSourceIndex;
        var reorderTarget = _reorderHoverIndex;

        _isPointerDown = false;
        _isDragging = false;
        CancelReorder();
        e.Pointer.Capture(null);

        if (reorderSource >= 0)
        {
            if (reorderTarget != reorderSource)
                ReorderRequested?.Invoke(this, new ReorderEventArgs(reorderSource, reorderTarget));

            InvalidateVisual();
            return;
        }

        if (wasDragging)
        {
            AnimateTo(Math.Round(_displayOffset));
            return;
        }

        // A press that never became a drag is a click: bring whichever page was hit to centre.
        var clickedIndex = HitTestIndex(releasePoint);
        if (clickedIndex < 0)
            return;

        PublishSelection(clickedIndex);
        AnimateTo(clickedIndex);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        // A normal release resolves itself in OnPointerReleased; this only handles capture
        // being taken away mid-gesture, which abandons the drag.
        if (!_isPointerDown)
            return;

        _isPointerDown = false;
        _isDragging = false;
        CancelReorder();
        AnimateTo(Math.Round(_displayOffset));
    }

    private void BeginReorder()
    {
        // Freeze the strip: while a page is carried, only that page moves. Leaving a glide
        // running would slide the row out from under the drop target.
        _targetOffset = _displayOffset;

        _reorderSourceIndex = (int)ClampToRange(Math.Round(_displayOffset));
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
            DrawPage(ctx, borderPen, index, SlotCentreY(slot), slot - _displayOffset);
        }

        if (IsReordering)
            DrawPage(ctx, borderPen, _reorderSourceIndex, _reorderPressCentreY + _reorderDeltaY, 0, isCarried: true);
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

    private void DrawPage(DrawingContext ctx, IPen? borderPen, int index, double centreY, double distance,
        bool isCarried = false)
    {
        var size = _pageSizes[index];

        var pageRect = new Rect(
            (Bounds.Width - size.Width) / 2,
            centreY - size.Height / 2,
            size.Width,
            size.Height);

        if (pageRect.Bottom < 0 || pageRect.Top > Bounds.Height)
            return;

        var opacity = isCarried ? 1 : 1 - (1 - _neighbourOpacity) * Math.Min(Math.Abs(distance), 1);
        var image = _items[index].Image;

        using (ctx.PushOpacity(opacity))
        {
            ctx.DrawRectangle(PageBackground, borderPen, pageRect.Inflate(_pageBorderThickness / 2),
                _pageCornerRadius, _pageCornerRadius);
            ctx.DrawImage(image, pageRect);
        }

        _itemHits.Add((pageRect, index));
    }

    private static Size FitUniform(Size source, Size box)
    {
        if (source.Width <= 0 || source.Height <= 0 || box.Width <= 0 || box.Height <= 0)
            return box;

        var scale = Math.Min(box.Width / source.Width, box.Height / source.Height);

        return new Size(source.Width * scale, source.Height * scale);
    }
}
