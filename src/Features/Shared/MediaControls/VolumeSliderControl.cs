using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using System.Globalization;

namespace Rehearse.Features.Shared.MediaControls;

/// <summary>
/// Direct click-and-drag horizontal volume slider designed to sit inside a recessed capsule,
/// matching the visual weight, typography, and bottom progress track of <see cref="ScrubbableSpeedControl"/>.
/// </summary>
public sealed class VolumeSliderControl : Control
{
    public static readonly StyledProperty<double> SliderPositionProperty =
        AvaloniaProperty.Register<VolumeSliderControl, double>(
            nameof(SliderPosition),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> VolumeProperty =
        AvaloniaProperty.Register<VolumeSliderControl, double>(nameof(Volume));

    public double SliderPosition
    {
        get => GetValue(SliderPositionProperty);
        set => SetValue(SliderPositionProperty, value);
    }

    public double Volume
    {
        get => GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    private const double _indicatorWidth = 1.5;

    private static readonly IBrush _fillRestBrush = new SolidColorBrush(Color.FromArgb(26, 196, 132, 58));
    private static readonly IBrush _fillHoverBrush = new SolidColorBrush(Color.FromArgb(42, 196, 132, 58));
    private static readonly IBrush _fillDragBrush = new SolidColorBrush(Color.FromArgb(62, 196, 132, 58));
    private static readonly IBrush _indicatorRestBrush = new SolidColorBrush(Color.FromArgb(80, 214, 152, 76));
    private static readonly IBrush _indicatorActiveBrush = new SolidColorBrush(Color.FromArgb(180, 240, 236, 232));

    private bool _isDragging;

    static VolumeSliderControl()
    {
        AffectsRender<VolumeSliderControl>(SliderPositionProperty, VolumeProperty);
    }

    public VolumeSliderControl()
    {
        Focusable = false;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var isActive = _isDragging || IsPointerOver;

        var bg = _isDragging
            ? CapsuleBarRenderer.ActiveBg
            : IsPointerOver
                ? CapsuleBarRenderer.HoverBg
                : Brushes.Transparent;
        context.FillRectangle(bg, bounds);

        var fillRatio = Math.Clamp(SliderPosition / 100.0, 0.0, 1.0);
        var bodyHeight = Math.Max(0, bounds.Height - CapsuleBarRenderer.BarHeight);
        if (fillRatio > 0 && bodyHeight > 0)
        {
            var fillWidth = bounds.Width * fillRatio;
            var fillBrush = _isDragging
                ? _fillDragBrush
                : IsPointerOver
                    ? _fillHoverBrush
                    : _fillRestBrush;
            context.FillRectangle(fillBrush, new Rect(0, 0, fillWidth, bodyHeight));

            if (fillRatio < 1.0)
            {
                var indicatorX = Math.Clamp(fillWidth - _indicatorWidth / 2.0, 0, Math.Max(0, bounds.Width - _indicatorWidth));
                context.FillRectangle(
                    isActive ? _indicatorActiveBrush : _indicatorRestBrush,
                    new Rect(indicatorX, 0, _indicatorWidth, bodyHeight));
            }
        }

        CapsuleBarRenderer.DrawBottomBar(context, bounds, fillRatio, isActive);

        var label = string.Format(CultureInfo.CurrentCulture, "{0:0}%", Volume);
        var textBrush = Volume <= 0 ? CapsuleBarRenderer.MutedTextBrush : CapsuleBarRenderer.TextBrush;
        CapsuleBarRenderer.DrawCenteredReadout(context, bounds, label, textBrush);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _isDragging = true;
        e.Pointer.Capture(this);
        UpdateSliderFromPointer(e.GetPosition(this).X);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDragging)
            return;

        UpdateSliderFromPointer(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
            return;

        _isDragging = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_isDragging)
            return;

        _isDragging = false;
        InvalidateVisual();
    }

    private void UpdateSliderFromPointer(double pointerX)
    {
        var width = Bounds.Width;
        if (width <= 0)
            return;

        SliderPosition = Math.Clamp(pointerX / width, 0.0, 1.0) * 100.0;
    }
}
