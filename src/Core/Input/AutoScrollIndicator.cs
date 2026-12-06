using Avalonia.Input;
using Avalonia.Media;

namespace Rehearse.Core.Input;

/// <summary>
/// Shared cursors and vector rendering for the middle-mouse autoscroll origin indicator.
/// </summary>
public static class AutoScrollIndicator
{
    public static readonly Cursor VerticalCursor = new(StandardCursorType.SizeNorthSouth);
    public static readonly Cursor HorizontalCursor = new(StandardCursorType.SizeWestEast);
    public static readonly Cursor AllCursor = new(StandardCursorType.SizeAll);

    private static readonly IBrush _fillBrush = new SolidColorBrush(Color.FromArgb(185, 24, 24, 28));
    private static readonly IBrush _glyphBrush = new SolidColorBrush(Color.FromArgb(220, 240, 236, 232));
    private static readonly IPen _borderPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 240, 236, 232)), 1.5);

    public static Cursor CursorForAxes(bool allowHorizontal, bool allowVertical)
    {
        return (allowHorizontal, allowVertical) switch
        {
            (true, true) => AllCursor,
            (true, false) => HorizontalCursor,
            _ => VerticalCursor
        };
    }

    public static void Draw(DrawingContext ctx, Point origin, bool allowHorizontal, bool allowVertical = true)
    {
        const double outerRadius = 14;
        const double dotRadius = 2.2;
        const double arrowTipOffset = 10.5;
        const double arrowBaseOffset = 6.5;
        const double arrowHalfWidth = 3.2;

        ctx.DrawEllipse(_fillBrush, _borderPen, origin, outerRadius, outerRadius);
        ctx.DrawEllipse(_glyphBrush, null, origin, dotRadius, dotRadius);

        if (allowVertical)
        {
            DrawArrowTriangle(ctx,
                new Point(origin.X, origin.Y - arrowTipOffset),
                new Point(origin.X - arrowHalfWidth, origin.Y - arrowBaseOffset),
                new Point(origin.X + arrowHalfWidth, origin.Y - arrowBaseOffset));

            DrawArrowTriangle(ctx,
                new Point(origin.X, origin.Y + arrowTipOffset),
                new Point(origin.X - arrowHalfWidth, origin.Y + arrowBaseOffset),
                new Point(origin.X + arrowHalfWidth, origin.Y + arrowBaseOffset));
        }

        if (allowHorizontal)
        {
            DrawArrowTriangle(ctx,
                new Point(origin.X - arrowTipOffset, origin.Y),
                new Point(origin.X - arrowBaseOffset, origin.Y - arrowHalfWidth),
                new Point(origin.X - arrowBaseOffset, origin.Y + arrowHalfWidth));

            DrawArrowTriangle(ctx,
                new Point(origin.X + arrowTipOffset, origin.Y),
                new Point(origin.X + arrowBaseOffset, origin.Y - arrowHalfWidth),
                new Point(origin.X + arrowBaseOffset, origin.Y + arrowHalfWidth));
        }
    }

    private static void DrawArrowTriangle(DrawingContext ctx, Point tip, Point left, Point right)
    {
        var geometry = new StreamGeometry();
        using (var geoCtx = geometry.Open())
        {
            geoCtx.BeginFigure(tip, isFilled: true);
            geoCtx.LineTo(left);
            geoCtx.LineTo(right);
            geoCtx.EndFigure(isClosed: true);
        }

        ctx.DrawGeometry(_glyphBrush, null, geometry);
    }
}
