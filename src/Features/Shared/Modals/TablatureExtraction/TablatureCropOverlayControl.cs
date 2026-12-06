using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Rehearse.Services.TablatureExtraction.Models;

namespace Rehearse.Features.Shared.Modals.TablatureExtraction;

/// <summary>
/// Displays a video preview frame with a draggable 8-handle normalized crop rectangle overlay.
/// </summary>
public sealed class TablatureCropOverlayControl : Control
{
    private const double _handleHitRadius = 9.0;
    private const double _handleDrawRadius = 4.5;
    private const double _minNormalizedWidth = 0.06;
    private const double _minNormalizedHeight = 0.03;

    public static readonly StyledProperty<Bitmap?> PreviewBitmapProperty =
        AvaloniaProperty.Register<TablatureCropOverlayControl, Bitmap?>(nameof(PreviewBitmap));

    public static readonly StyledProperty<NormalizedRect> CropRectProperty =
        AvaloniaProperty.Register<TablatureCropOverlayControl, NormalizedRect>(
            nameof(CropRect),
            new NormalizedRect(0.05, 0.65, 0.90, 0.28),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<NormalizedRect?> SecondaryCropRectProperty =
        AvaloniaProperty.Register<TablatureCropOverlayControl, NormalizedRect?>(nameof(SecondaryCropRect));

    public Bitmap? PreviewBitmap
    {
        get => GetValue(PreviewBitmapProperty);
        set => SetValue(PreviewBitmapProperty, value);
    }

    public NormalizedRect CropRect
    {
        get => GetValue(CropRectProperty);
        set => SetValue(CropRectProperty, value);
    }

    public NormalizedRect? SecondaryCropRect
    {
        get => GetValue(SecondaryCropRectProperty);
        set => SetValue(SecondaryCropRectProperty, value);
    }

    private enum DragHandle
    {
        None,
        Move,
        TopLeft,
        Top,
        TopRight,
        Right,
        BottomRight,
        Bottom,
        BottomLeft,
        Left
    }

    private DragHandle _activeHandle = DragHandle.None;
    private Point _dragStartPoint;
    private NormalizedRect _dragStartRect;

    private static readonly IBrush _dimBrush = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0));
    private static readonly IBrush _handleFill = Brushes.White;
    private static readonly Pen _borderPen = new(new SolidColorBrush(Color.Parse("#F59E0B")), 2);
    private static readonly Pen _secondaryPen = new(new SolidColorBrush(Color.Parse("#60A5FA")), 1.5, DashStyle.Dash);
    private static readonly Pen _handleStroke = new(new SolidColorBrush(Color.Parse("#1F2937")), 1.5);

    static TablatureCropOverlayControl()
    {
        AffectsRender<TablatureCropOverlayControl>(PreviewBitmapProperty, CropRectProperty, SecondaryCropRectProperty);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));

        var bitmap = PreviewBitmap;
        if (bitmap == null)
            return;

        var imgRect = CalculateImageRect(bitmap);
        if (imgRect.Width <= 0 || imgRect.Height <= 0)
            return;

        context.DrawImage(bitmap, imgRect);

        var crop = ToControlRect(CropRect, imgRect);

        // Dim exterior around the active crop region.
        if (crop.Top > imgRect.Top)
            context.FillRectangle(_dimBrush, new Rect(imgRect.Left, imgRect.Top, imgRect.Width, crop.Top - imgRect.Top));

        if (crop.Bottom < imgRect.Bottom)
            context.FillRectangle(_dimBrush, new Rect(imgRect.Left, crop.Bottom, imgRect.Width, imgRect.Bottom - crop.Bottom));

        if (crop.Left > imgRect.Left)
            context.FillRectangle(_dimBrush, new Rect(imgRect.Left, crop.Top, crop.Left - imgRect.Left, crop.Height));

        if (crop.Right < imgRect.Right)
            context.FillRectangle(_dimBrush, new Rect(crop.Right, crop.Top, imgRect.Right - crop.Right, crop.Height));

        if (SecondaryCropRect is { } secondary)
        {
            var secRect = ToControlRect(secondary, imgRect);
            context.DrawRectangle(null, _secondaryPen, secRect);
        }

        context.DrawRectangle(null, _borderPen, crop);

        foreach (var pt in GetHandlePoints(crop))
            context.DrawEllipse(_handleFill, _handleStroke, pt, _handleDrawRadius, _handleDrawRadius);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (PreviewBitmap == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var pos = e.GetPosition(this);
        var imgRect = CalculateImageRect(PreviewBitmap);
        var crop = ToControlRect(CropRect, imgRect);

        _activeHandle = HitTestHandle(pos, crop);
        if (_activeHandle == DragHandle.None)
            return;

        _dragStartPoint = pos;
        _dragStartRect = CropRect;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (PreviewBitmap == null)
            return;

        var pos = e.GetPosition(this);
        var imgRect = CalculateImageRect(PreviewBitmap);
        if (imgRect.Width <= 0 || imgRect.Height <= 0)
            return;

        if (_activeHandle == DragHandle.None)
        {
            var hovered = HitTestHandle(pos, ToControlRect(CropRect, imgRect));
            Cursor = GetCursorForHandle(hovered);
            return;
        }

        var dx = (pos.X - _dragStartPoint.X) / imgRect.Width;
        var dy = (pos.Y - _dragStartPoint.Y) / imgRect.Height;
        CropRect = ApplyDrag(_dragStartRect, _activeHandle, dx, dy);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_activeHandle != DragHandle.None)
        {
            _activeHandle = DragHandle.None;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private Rect CalculateImageRect(Bitmap bitmap)
    {
        var bw = (double)bitmap.PixelSize.Width;
        var bh = (double)bitmap.PixelSize.Height;
        if (bw <= 0 || bh <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
            return default;

        var scale = Math.Min(Bounds.Width / bw, Bounds.Height / bh);
        var w = bw * scale;
        var h = bh * scale;
        var x = (Bounds.Width - w) * 0.5;
        var y = (Bounds.Height - h) * 0.5;
        return new Rect(x, y, w, h);
    }

    private static Rect ToControlRect(NormalizedRect normalized, Rect imgRect)
    {
        return new Rect(
            imgRect.X + normalized.X * imgRect.Width,
            imgRect.Y + normalized.Y * imgRect.Height,
            normalized.Width * imgRect.Width,
            normalized.Height * imgRect.Height);
    }

    private static Point[] GetHandlePoints(Rect r) =>
    [
        new(r.Left, r.Top),
        new(r.Center.X, r.Top),
        new(r.Right, r.Top),
        new(r.Right, r.Center.Y),
        new(r.Right, r.Bottom),
        new(r.Center.X, r.Bottom),
        new(r.Left, r.Bottom),
        new(r.Left, r.Center.Y)
    ];

    private static DragHandle HitTestHandle(Point p, Rect r)
    {
        if (Near(p, new Point(r.Left, r.Top)))
            return DragHandle.TopLeft;
        if (Near(p, new Point(r.Right, r.Top)))
            return DragHandle.TopRight;
        if (Near(p, new Point(r.Right, r.Bottom)))
            return DragHandle.BottomRight;
        if (Near(p, new Point(r.Left, r.Bottom)))
            return DragHandle.BottomLeft;
        if (Math.Abs(p.Y - r.Top) <= _handleHitRadius && p.X >= r.Left && p.X <= r.Right)
            return DragHandle.Top;
        if (Math.Abs(p.Y - r.Bottom) <= _handleHitRadius && p.X >= r.Left && p.X <= r.Right)
            return DragHandle.Bottom;
        if (Math.Abs(p.X - r.Left) <= _handleHitRadius && p.Y >= r.Top && p.Y <= r.Bottom)
            return DragHandle.Left;
        if (Math.Abs(p.X - r.Right) <= _handleHitRadius && p.Y >= r.Top && p.Y <= r.Bottom)
            return DragHandle.Right;
        if (r.Contains(p))
            return DragHandle.Move;

        return DragHandle.None;
    }

    private static bool Near(Point a, Point b) =>
        Math.Abs(a.X - b.X) <= _handleHitRadius && Math.Abs(a.Y - b.Y) <= _handleHitRadius;

    private static Cursor GetCursorForHandle(DragHandle handle) => handle switch
    {
        DragHandle.TopLeft or DragHandle.BottomRight => new Cursor(StandardCursorType.TopLeftCorner),
        DragHandle.TopRight or DragHandle.BottomLeft => new Cursor(StandardCursorType.TopRightCorner),
        DragHandle.Top or DragHandle.Bottom => new Cursor(StandardCursorType.SizeNorthSouth),
        DragHandle.Left or DragHandle.Right => new Cursor(StandardCursorType.SizeWestEast),
        DragHandle.Move => new Cursor(StandardCursorType.SizeAll),
        _ => Cursor.Default
    };

    private static NormalizedRect ApplyDrag(NormalizedRect start, DragHandle handle, double dx, double dy)
    {
        var left = start.X;
        var top = start.Y;
        var right = start.X + start.Width;
        var bottom = start.Y + start.Height;

        if (handle == DragHandle.Move)
        {
            var clampedDx = Math.Clamp(dx, -left, 1.0 - right);
            var clampedDy = Math.Clamp(dy, -top, 1.0 - bottom);
            return new NormalizedRect(left + clampedDx, top + clampedDy, start.Width, start.Height);
        }

        if (handle is DragHandle.Left or DragHandle.TopLeft or DragHandle.BottomLeft)
            left = Math.Clamp(left + dx, 0.0, right - _minNormalizedWidth);

        if (handle is DragHandle.Right or DragHandle.TopRight or DragHandle.BottomRight)
            right = Math.Clamp(right + dx, left + _minNormalizedWidth, 1.0);

        if (handle is DragHandle.Top or DragHandle.TopLeft or DragHandle.TopRight)
            top = Math.Clamp(top + dy, 0.0, bottom - _minNormalizedHeight);

        if (handle is DragHandle.Bottom or DragHandle.BottomLeft or DragHandle.BottomRight)
            bottom = Math.Clamp(bottom + dy, top + _minNormalizedHeight, 1.0);

        return new NormalizedRect(left, top, right - left, bottom - top);
    }
}
