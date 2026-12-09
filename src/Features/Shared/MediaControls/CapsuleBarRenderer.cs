using Avalonia.Media;
using System.Globalization;

namespace Rehearse.Features.Shared.MediaControls;

internal static class CapsuleBarRenderer
{
    public const double BarHeight = 2.0;
    public const double RestTickHeight = 4.0;
    public const double ActiveNominalTickHeight = 7.0;

    public static readonly IBrush HoverBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
    public static readonly IBrush ActiveBg = new SolidColorBrush(Color.FromArgb(60, 196, 132, 58));
    public static readonly IBrush BarTrackBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
    public static readonly IBrush BarFillBrush = new SolidColorBrush(Color.FromArgb(140, 196, 132, 58));
    public static readonly IBrush BarFillActiveBrush = new SolidColorBrush(Color.FromArgb(220, 214, 152, 76));
    public static readonly IBrush BoostBarBrush = new SolidColorBrush(Color.FromArgb(175, 224, 96, 54));
    public static readonly IBrush BoostBarActiveBrush = new SolidColorBrush(Color.FromArgb(235, 238, 114, 68));
    public static readonly IBrush BoostFillRestBrush = CreateBottomGlowBrush(26, boost: true);
    public static readonly IBrush BoostFillHoverBrush = CreateBottomGlowBrush(56, boost: true);
    public static readonly IBrush BoostFillDragBrush = CreateBottomGlowBrush(86, boost: true);
    public static readonly IBrush NominalTickBrush = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255));
    public static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xEC, 0xE8));
    public static readonly IBrush MutedTextBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0x88, 0x83));

    private static readonly Typeface _readoutTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private const double _readoutFontSize = 12.0;

    public static LinearGradientBrush CreateBottomGlowBrush(byte bottomAlpha, bool boost)
    {
        var r = boost ? (byte)224 : (byte)196;
        var g = boost ? (byte)96 : (byte)132;
        var b = boost ? (byte)54 : (byte)58;
        return new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(0, r, g, b), 0.15),
                new GradientStop(Color.FromArgb(bottomAlpha, r, g, b), 1.0)
            ]
        };
    }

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

    public static void DrawBoostBottomBar(
        DrawingContext context,
        Rect bounds,
        double fillRatio,
        double nominalRatio,
        bool hasBoostZone,
        bool isActive)
    {
        var clampedFill = Math.Clamp(fillRatio, 0.0, 1.0);
        DrawBottomBar(context, bounds, Math.Min(clampedFill, nominalRatio), isActive);

        if (hasBoostZone && clampedFill > nominalRatio && bounds.Width > 0)
        {
            var barY = bounds.Bottom - BarHeight;
            var boostStartX = bounds.X + bounds.Width * nominalRatio;
            var boostWidth = bounds.Width * (clampedFill - nominalRatio);
            var boostBarBrush = isActive ? BoostBarActiveBrush : BoostBarBrush;
            context.FillRectangle(boostBarBrush, new Rect(boostStartX, barY, boostWidth, BarHeight));
        }
    }

    public static void DrawBoostGlow(
        DrawingContext context,
        Rect bounds,
        double fillRatio,
        double nominalRatio,
        bool isDragging,
        bool isPointerOver)
    {
        var clampedFill = Math.Clamp(fillRatio, 0.0, 1.0);
        var bodyHeight = Math.Max(0, bounds.Height - BarHeight);
        if (clampedFill <= nominalRatio || bodyHeight <= 0 || bounds.Width <= 0)
            return;

        var boostStartX = bounds.X + bounds.Width * nominalRatio;
        var boostWidth = bounds.Width * (clampedFill - nominalRatio);
        var boostBrush = isDragging
            ? BoostFillDragBrush
            : isPointerOver
                ? BoostFillHoverBrush
                : BoostFillRestBrush;
        context.FillRectangle(boostBrush, new Rect(boostStartX, bounds.Y, boostWidth, bodyHeight));
    }

    public static void DrawNominalTick(DrawingContext context, Rect bounds, double nominalRatio, bool isActive)
    {
        var bodyHeight = Math.Max(0, bounds.Height - BarHeight);
        if (bodyHeight <= 0 || bounds.Width <= 0)
            return;

        var nominalTickX = bounds.X + bounds.Width * nominalRatio;
        var nominalTickHeight = isActive ? Math.Min(bodyHeight, ActiveNominalTickHeight) : RestTickHeight;
        var nominalTickY = Math.Max(0, bodyHeight - nominalTickHeight);
        context.FillRectangle(NominalTickBrush, new Rect(nominalTickX - 0.5, nominalTickY, 1.0, nominalTickHeight));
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
