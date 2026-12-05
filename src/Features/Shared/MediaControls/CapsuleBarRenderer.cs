using Avalonia.Media;
using System.Globalization;

namespace Rehearse.Features.Shared.MediaControls;

internal static class CapsuleBarRenderer
{
    public const double BarHeight = 2.0;

    public static readonly IBrush HoverBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
    public static readonly IBrush ActiveBg = new SolidColorBrush(Color.FromArgb(60, 196, 132, 58));
    public static readonly IBrush BarTrackBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
    public static readonly IBrush BarFillBrush = new SolidColorBrush(Color.FromArgb(140, 196, 132, 58));
    public static readonly IBrush BarFillActiveBrush = new SolidColorBrush(Color.FromArgb(220, 214, 152, 76));
    public static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xEC, 0xE8));
    public static readonly IBrush MutedTextBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0x88, 0x83));

    private static readonly Typeface _readoutTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private const double _readoutFontSize = 12.0;

    public static void DrawBottomBar(DrawingContext context, Rect bounds, double fillRatio, bool isActive)
    {
        var barY = bounds.Bottom - BarHeight;
        context.FillRectangle(BarTrackBrush, new Rect(bounds.X, barY, bounds.Width, BarHeight));

        var clamped = Math.Clamp(fillRatio, 0.0, 1.0);
        if (clamped > 0)
        {
            var fillRect = new Rect(bounds.X, barY, bounds.Width * clamped, BarHeight);
            context.FillRectangle(isActive ? BarFillActiveBrush : BarFillBrush, fillRect);
        }
    }

    public static void DrawCenteredReadout(DrawingContext context, Rect bounds, string text, IBrush? brush = null)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            _readoutTypeface,
            _readoutFontSize,
            brush ?? TextBrush);

        var textOrigin = new Point(
            (bounds.Width - formatted.Width) / 2.0,
            (bounds.Height - formatted.Height) / 2.0 - 0.5);
        context.DrawText(formatted, textOrigin);
    }
}
