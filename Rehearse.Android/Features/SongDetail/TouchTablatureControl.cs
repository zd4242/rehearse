using System.Diagnostics;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

namespace Rehearse.Mobile.Features.SongDetail;

/// <summary>
/// Touch-first vertical continuous-scroll tablature viewer supporting single-finger scroll with
/// momentum fling, two-finger pinch-to-zoom anchored at the pinch midpoint, zoomed panning,
/// and double-tap zoom toggle.
/// </summary>
public sealed class TouchTablatureControl : Control
{
    private const double _pageGap = 8;
    private const double _horizontalPadding = 2;
    private const double _verticalPadding = 4;
    private const double _doubleTapMaxIntervalMs = 260;
    private const double _doubleTapMaxDistance = 32;
    private const double _doubleTapZoomLevel = 2.0;
    private const double _flingDecayPerSecond = 5.5;
    private const double _minFlingVelocity = 25;

    public event EventHandler? SingleTapped;

    public static readonly StyledProperty<IReadOnlyList<TablatureImage>?> PagesProperty =
        AvaloniaProperty.Register<TouchTablatureControl, IReadOnlyList<TablatureImage>?>(nameof(Pages));

    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<TouchTablatureControl, double>(
            nameof(Zoom),
            TablatureZoom.Min,
            defaultBindingMode: BindingMode.TwoWay,
            coerce: (_, z) => TablatureZoom.Clamp(z));

    public static readonly StyledProperty<int> CurrentPageNumberProperty =
        AvaloniaProperty.Register<TouchTablatureControl, int>(
            nameof(CurrentPageNumber),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> ScrollFractionProperty =
        AvaloniaProperty.Register<TouchTablatureControl, double>(
            nameof(ScrollFraction),
            defaultBindingMode: BindingMode.TwoWay);

    public IReadOnlyList<TablatureImage>? Pages
    {
        get => GetValue(PagesProperty);
        set => SetValue(PagesProperty, value);
    }

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public int CurrentPageNumber
    {
        get => GetValue(CurrentPageNumberProperty);
        set => SetValue(CurrentPageNumberProperty, value);
    }

    public double ScrollFraction
    {
        get => GetValue(ScrollFractionProperty);
        set => SetValue(ScrollFractionProperty, value);
    }

    private readonly List<Rect> _pageRects = [];
    private double _contentHeight;
    private double _maxPanX;
    private double _scrollY;
    private double _panX;
    private double _pendingRestoreFraction = -1;
    private bool _updatingScrollFraction;

    // Multi-touch pointer tracking
    private readonly Dictionary<int, Point> _activePointers = [];
    private int? _dragPointerId;
    private Point _lastDragPoint;
    private long _lastDragTicks;
    private double _velocityY;
    private double _velocityX;
    private double _pinchStartDistance;
    private double _pinchStartZoom;
    private Point _lastPinchMidpoint;
    private bool _hadMultiTouchInGesture;
    private Point _pressStartPoint;
    private bool _movedBeyondTap;

    // Double-tap / single-tap tracking
    private long _lastTapTicks;
    private Point _lastTapPoint;
    private readonly DispatcherTimer _singleTapTimer;

    private readonly DispatcherTimer _flingTimer;
    private long _lastFlingTicks;

    private static readonly IBrush _pageBackgroundBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IPen _pageBorderPen = new Pen(new SolidColorBrush(Color.Parse("#403C3A")), 1);

    static TouchTablatureControl()
    {
        AffectsRender<TouchTablatureControl>(PagesProperty, ZoomProperty);
    }

    public TouchTablatureControl()
    {
        ClipToBounds = true;

        _flingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _flingTimer.Tick += OnFlingTick;

        _singleTapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(_doubleTapMaxIntervalMs) };
        _singleTapTimer.Tick += OnSingleTapTimerTick;
    }

    public void ResetZoom()
    {
        StopFling();
        SetZoomAnchored(TablatureZoom.Min, new Point(Bounds.Width / 2, Bounds.Height / 2));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PagesProperty)
        {
            StopFling();
            _activePointers.Clear();
            _dragPointerId = null;
            _panX = 0;
            _scrollY = 0;
            _pendingRestoreFraction = ScrollFraction;
            RecalculateLayout(preserveRelativePosition: false);
            InvalidateVisual();
        }
        else if (change.Property == ZoomProperty)
        {
            RecalculateLayout(preserveRelativePosition: true);
            InvalidateVisual();
        }
        else if (change.Property == ScrollFractionProperty && !_updatingScrollFraction)
        {
            var fraction = Math.Clamp(ScrollFraction, 0, 1);
            if (_contentHeight > Bounds.Height && Bounds.Height > 0)
            {
                _scrollY = fraction * MaxScrollY;
                UpdateCurrentPage();
                InvalidateVisual();
            }
            else
            {
                _pendingRestoreFraction = fraction;
            }
        }
        else if (change.Property == BoundsProperty)
        {
            RecalculateLayout(preserveRelativePosition: true);
            InvalidateVisual();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopFling();
        _singleTapTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private double MaxScrollY => Math.Max(0, _contentHeight - Bounds.Height);

    private void RecalculateLayout(bool preserveRelativePosition)
    {
        var previousFraction = MaxScrollY > 0 ? Math.Clamp(_scrollY / MaxScrollY, 0, 1) : 0;

        _pageRects.Clear();
        _contentHeight = 0;
        _maxPanX = 0;

        var pages = Pages;
        if (pages is null || pages.Count == 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            CurrentPageNumber = 0;
            return;
        }

        var baseAvailableWidth = Math.Max(1, Bounds.Width - _horizontalPadding * 2);
        var targetWidth = baseAvailableWidth * Zoom;
        var y = _verticalPadding;
        double widest = 0;

        foreach (var page in pages)
        {
            var pixelSize = page.Image.Size;
            var aspect = pixelSize.Width > 0 ? pixelSize.Height / pixelSize.Width : 1.0;
            var width = targetWidth;
            var height = Math.Max(1, width * aspect);
            var x = (Bounds.Width - width) / 2;

            _pageRects.Add(new Rect(x, y, width, height));
            y += height + _pageGap;
            widest = Math.Max(widest, width);
        }

        _contentHeight = y - _pageGap + _verticalPadding;
        _maxPanX = Math.Max(0, (widest - baseAvailableWidth) / 2);

        if (_pendingRestoreFraction >= 0 && MaxScrollY > 0)
        {
            _scrollY = Math.Clamp(_pendingRestoreFraction, 0, 1) * MaxScrollY;
            _pendingRestoreFraction = -1;
        }
        else if (preserveRelativePosition && MaxScrollY > 0)
        {
            _scrollY = previousFraction * MaxScrollY;
        }

        ClampOffsets();
        UpdateCurrentPage();
    }

    private void ClampOffsets()
    {
        _scrollY = Math.Clamp(_scrollY, 0, MaxScrollY);
        _panX = Math.Clamp(_panX, -_maxPanX, _maxPanX);
    }

    private void UpdateCurrentPage()
    {
        if (_pageRects.Count == 0)
        {
            CurrentPageNumber = 0;
            return;
        }

        var viewportCenterY = _scrollY + Bounds.Height * 0.4;
        var pageIndex = _pageRects.Count - 1;
        for (var i = 0; i < _pageRects.Count; i++)
        {
            if (viewportCenterY <= _pageRects[i].Bottom + _pageGap / 2)
            {
                pageIndex = i;
                break;
            }
        }

        CurrentPageNumber = pageIndex + 1;

        var fraction = MaxScrollY > 0 ? Math.Clamp(_scrollY / MaxScrollY, 0, 1) : 0;
        if (Math.Abs(fraction - ScrollFraction) > 0.005)
        {
            _updatingScrollFraction = true;
            try
            {
                ScrollFraction = fraction;
            }
            finally
            {
                _updatingScrollFraction = false;
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var pages = Pages;
        if (pages is null || pages.Count == 0 || _pageRects.Count != pages.Count)
            return;

        var viewportTop = 0.0;
        var viewportBottom = Bounds.Height;

        for (var i = 0; i < pages.Count; i++)
        {
            var layoutRect = _pageRects[i];
            var drawRect = new Rect(
                layoutRect.X + _panX,
                layoutRect.Y - _scrollY,
                layoutRect.Width,
                layoutRect.Height);

            if (drawRect.Bottom < viewportTop || drawRect.Top > viewportBottom)
                continue;

            context.DrawRectangle(_pageBackgroundBrush, _pageBorderPen, drawRect, 4, 4);
            context.DrawImage(pages[i].Image, drawRect);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        var pos = e.GetPosition(this);
        var pointerId = e.Pointer.Id;
        StopFling();

        _activePointers[pointerId] = pos;
        e.Pointer.Capture(this);

        if (_activePointers.Count == 1)
        {
            _dragPointerId = pointerId;
            _lastDragPoint = pos;
            _lastDragTicks = Stopwatch.GetTimestamp();
            _velocityX = 0;
            _velocityY = 0;
            _pressStartPoint = pos;
            _movedBeyondTap = false;
            _hadMultiTouchInGesture = false;
        }
        else if (_activePointers.Count == 2)
        {
            _hadMultiTouchInGesture = true;
            _dragPointerId = null;
            BeginPinch();
        }

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        var pointerId = e.Pointer.Id;
        if (!_activePointers.ContainsKey(pointerId))
            return;

        var pos = e.GetPosition(this);
        _activePointers[pointerId] = pos;

        if (_activePointers.Count >= 2)
        {
            UpdatePinch();
            e.Handled = true;
            return;
        }

        if (_dragPointerId == pointerId)
        {
            var dx = pos.X - _lastDragPoint.X;
            var dy = pos.Y - _lastDragPoint.Y;

            if (Distance(pos, _pressStartPoint) > 10)
                _movedBeyondTap = true;

            var now = Stopwatch.GetTimestamp();
            var dt = (now - _lastDragTicks) / (double)Stopwatch.Frequency;
            if (dt > 0.001)
            {
                var instVx = dx / dt;
                var instVy = -dy / dt;
                _velocityX = _velocityX * 0.5 + instVx * 0.5;
                _velocityY = _velocityY * 0.5 + instVy * 0.5;
            }

            _scrollY -= dy;
            if (_maxPanX > 0)
                _panX += dx;

            ClampOffsets();
            UpdateCurrentPage();
            InvalidateVisual();

            _lastDragPoint = pos;
            _lastDragTicks = now;
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        HandlePointerUp(e.Pointer, e.GetPosition(this), isCancel: false);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        HandlePointerUp(e.Pointer, default, isCancel: true);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var targetZoom = TablatureZoom.ByWheelDelta(Zoom, e.Delta.Y);
            SetZoomAnchored(targetZoom, e.GetPosition(this));
        }
        else
        {
            _scrollY -= e.Delta.Y * 60;
            ClampOffsets();
            UpdateCurrentPage();
            InvalidateVisual();
        }

        e.Handled = true;
    }

    private void HandlePointerUp(IPointer pointer, Point releasePos, bool isCancel)
    {
        var pointerId = pointer.Id;
        _activePointers.Remove(pointerId);

        if (pointer.Captured == this)
            pointer.Capture(null);

        if (_activePointers.Count == 1)
        {
            // Transition smoothly back to single-finger pan after lifting one pinch finger.
            var remaining = _activePointers.First();
            _dragPointerId = remaining.Key;
            _lastDragPoint = remaining.Value;
            _lastDragTicks = Stopwatch.GetTimestamp();
            _velocityX = 0;
            _velocityY = 0;
            return;
        }

        if (_activePointers.Count > 1)
        {
            BeginPinch();
            return;
        }

        _dragPointerId = null;

        if (!isCancel && !_hadMultiTouchInGesture && !_movedBeyondTap)
        {
            HandleSingleTap(releasePos);
            return;
        }

        if (!isCancel && !_hadMultiTouchInGesture)
        {
            var elapsedSinceMove = (Stopwatch.GetTimestamp() - _lastDragTicks) / (double)Stopwatch.Frequency;
            if (elapsedSinceMove < 0.08
                && (Math.Abs(_velocityY) > _minFlingVelocity || Math.Abs(_velocityX) > _minFlingVelocity))
            {
                StartFling();
            }
        }
    }

    private void HandleSingleTap(Point tapPoint)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsedMs = (now - _lastTapTicks) * 1000.0 / Stopwatch.Frequency;

        if (_lastTapTicks > 0
            && elapsedMs <= _doubleTapMaxIntervalMs
            && Distance(tapPoint, _lastTapPoint) <= _doubleTapMaxDistance)
        {
            _singleTapTimer.Stop();
            _lastTapTicks = 0;
            var targetZoom = TablatureZoom.IsZoomed(Zoom) ? TablatureZoom.Min : _doubleTapZoomLevel;
            SetZoomAnchored(targetZoom, tapPoint);
        }
        else
        {
            _lastTapTicks = now;
            _lastTapPoint = tapPoint;
            _singleTapTimer.Stop();
            _singleTapTimer.Start();
        }
    }

    private void OnSingleTapTimerTick(object? sender, EventArgs e)
    {
        _singleTapTimer.Stop();
        _lastTapTicks = 0;
        SingleTapped?.Invoke(this, EventArgs.Empty);
    }

    private void BeginPinch()
    {
        var points = _activePointers.Values.Take(2).ToList();
        if (points.Count < 2)
            return;

        _pinchStartDistance = Math.Max(1, Distance(points[0], points[1]));
        _pinchStartZoom = Zoom;
        _lastPinchMidpoint = Midpoint(points[0], points[1]);
    }

    private void UpdatePinch()
    {
        var points = _activePointers.Values.Take(2).ToList();
        if (points.Count < 2)
            return;

        var currentDistance = Math.Max(1, Distance(points[0], points[1]));
        var midpoint = Midpoint(points[0], points[1]);

        var scaleFactor = currentDistance / _pinchStartDistance;
        var targetZoom = TablatureZoom.Clamp(_pinchStartZoom * scaleFactor);

        var panDx = midpoint.X - _lastPinchMidpoint.X;
        var panDy = midpoint.Y - _lastPinchMidpoint.Y;
        _lastPinchMidpoint = midpoint;

        SetZoomAnchored(targetZoom, midpoint, panDx, panDy);
    }

    private void SetZoomAnchored(double newZoom, Point anchor, double extraPanX = 0, double extraPanY = 0)
    {
        var oldZoom = Zoom;
        var clampedZoom = TablatureZoom.Clamp(newZoom);
        var ratio = oldZoom > 0 ? clampedZoom / oldZoom : 1.0;

        var contentAnchorY = _scrollY + anchor.Y;
        var offsetFromCenterX = anchor.X - Bounds.Width / 2 - _panX;

        Zoom = clampedZoom;
        RecalculateLayout(preserveRelativePosition: false);

        _scrollY = contentAnchorY * ratio - anchor.Y - extraPanY;
        _panX = anchor.X - Bounds.Width / 2 - offsetFromCenterX * ratio + extraPanX;

        if (!TablatureZoom.IsZoomed(clampedZoom))
            _panX = 0;

        ClampOffsets();
        UpdateCurrentPage();
        InvalidateVisual();
    }

    private void StartFling()
    {
        _lastFlingTicks = Stopwatch.GetTimestamp();
        if (!_flingTimer.IsEnabled)
            _flingTimer.Start();
    }

    private void StopFling()
    {
        if (_flingTimer.IsEnabled)
            _flingTimer.Stop();

        _velocityX = 0;
        _velocityY = 0;
    }

    private void OnFlingTick(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Clamp((now - _lastFlingTicks) / (double)Stopwatch.Frequency, 0.001, 0.05);
        _lastFlingTicks = now;

        _scrollY += _velocityY * dt;
        if (_maxPanX > 0)
            _panX += _velocityX * dt;

        var decay = Math.Exp(-_flingDecayPerSecond * dt);
        _velocityY *= decay;
        _velocityX *= decay;

        var prevScrollY = _scrollY;
        var prevPanX = _panX;
        ClampOffsets();

        if (Math.Abs(_scrollY - prevScrollY) > 0.5)
            _velocityY = 0;

        if (Math.Abs(_panX - prevPanX) > 0.5)
            _velocityX = 0;

        UpdateCurrentPage();
        InvalidateVisual();

        if (Math.Abs(_velocityY) < _minFlingVelocity && Math.Abs(_velocityX) < _minFlingVelocity)
            StopFling();
    }

    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static Point Midpoint(Point a, Point b) =>
        new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
}
