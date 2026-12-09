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

    public static readonly StyledProperty<double> MaxVolumeProperty =
        AvaloniaProperty.Register<VolumeSliderControl, double>(
            nameof(MaxVolume),
            defaultValue: PlaybackDefaults.NominalMaxVolume);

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

    public double MaxVolume
    {
        get => GetValue(MaxVolumeProperty);
        set => SetValue(MaxVolumeProperty, value);
    }

    private const double _indicatorWidth = 1.5;
    private const double _trackInsetX = 6.0;
    private const double _nominalDetentRadius = 0.02;

    private static readonly IBrush _fillRestBrush = CapsuleBarRenderer.CreateBottomGlowBrush(20, boost: false);
    private static readonly IBrush _fillHoverBrush = CapsuleBarRenderer.CreateBottomGlowBrush(44, boost: false);
    private static readonly IBrush _fillDragBrush = CapsuleBarRenderer.CreateBottomGlowBrush(72, boost: false);
    private static readonly IBrush _indicatorRestBrush = new SolidColorBrush(Color.FromArgb(140, 214, 152, 76));
    private static readonly IBrush _indicatorActiveBrush = new SolidColorBrush(Color.FromArgb(190, 240, 236, 232));

    private bool _isDragging;
    private bool _clickClampedToNominal;

    static VolumeSliderControl()
    {
        AffectsRender<VolumeSliderControl>(SliderPositionProperty, VolumeProperty, MaxVolumeProperty);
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

        var trackLeft = Math.Min(_trackInsetX, bounds.Width / 2.0);
        var trackWidth = Math.Max(0, bounds.Width - trackLeft * 2.0);
        var trackBounds = new Rect(trackLeft, 0, trackWidth, bounds.Height);

        var hasBoostZone = MaxVolume > PlaybackDefaults.NominalMaxVolume;
        var nominalRatio = hasBoostZone ? PlaybackDefaults.NominalVolumeSliderPosition / 100.0 : 1.0;
        var fillRatio = Math.Clamp(SliderPosition / 100.0, 0.0, 1.0);
        var bodyHeight = Math.Max(0, bounds.Height - CapsuleBarRenderer.BarHeight);
        if (fillRatio > 0 && bodyHeight > 0 && trackWidth > 0)
        {
            var nominalFillRatio = Math.Min(fillRatio, nominalRatio);
            var fillWidth = trackWidth * nominalFillRatio;
            var fillBrush = _isDragging
                ? _fillDragBrush
                : IsPointerOver
                    ? _fillHoverBrush
                    : _fillRestBrush;
            context.FillRectangle(fillBrush, new Rect(trackLeft, 0, fillWidth, bodyHeight));

            if (hasBoostZone && fillRatio > nominalRatio)
                CapsuleBarRenderer.DrawBoostGlow(context, trackBounds, fillRatio, nominalRatio, _isDragging, IsPointerOver);

            if (fillRatio < 1.0)
            {
                var indicatorX = trackLeft + Math.Clamp(
                    trackWidth * fillRatio - _indicatorWidth / 2.0,
                    0,
                    Math.Max(0, trackWidth - _indicatorWidth));
                if (isActive)
                {
                    context.FillRectangle(_indicatorActiveBrush, new Rect(indicatorX, 0, _indicatorWidth, bodyHeight));
                }
                else
                {
                    var tickY = Math.Max(0, bodyHeight - CapsuleBarRenderer.RestTickHeight);
                    context.FillRectangle(_indicatorRestBrush, new Rect(indicatorX, tickY, _indicatorWidth, CapsuleBarRenderer.RestTickHeight));
                }
            }
        }

        if (hasBoostZone)
            CapsuleBarRenderer.DrawNominalTick(context, trackBounds, nominalRatio, isActive);

        CapsuleBarRenderer.DrawBoostBottomBar(context, trackBounds, fillRatio, nominalRatio, hasBoostZone, isActive);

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
        _clickClampedToNominal = false;
        if (MaxVolume > PlaybackDefaults.NominalMaxVolume && Volume < PlaybackDefaults.NominalMaxVolume)
        {
            var trackLeft = Math.Min(_trackInsetX, Bounds.Width / 2.0);
            var trackWidth = Bounds.Width - trackLeft * 2.0;
            if (trackWidth > 0)
            {
                var rawRatio = Math.Clamp((e.GetPosition(this).X - trackLeft) / trackWidth, 0.0, 1.0);
                var nominalRatio = PlaybackDefaults.NominalVolumeSliderPosition / 100.0;
                if (rawRatio > nominalRatio)
                    _clickClampedToNominal = true;
            }
        }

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
        _clickClampedToNominal = false;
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
        _clickClampedToNominal = false;
        InvalidateVisual();
    }

    private void UpdateSliderFromPointer(double pointerX)
    {
        var trackLeft = Math.Min(_trackInsetX, Bounds.Width / 2.0);
        var trackWidth = Bounds.Width - trackLeft * 2.0;
        if (trackWidth <= 0)
            return;

        var ratio = Math.Clamp((pointerX - trackLeft) / trackWidth, 0.0, 1.0);
        if (MaxVolume > PlaybackDefaults.NominalMaxVolume)
        {
            var nominalRatio = PlaybackDefaults.NominalVolumeSliderPosition / 100.0;
            if (_clickClampedToNominal)
                ratio = Math.Min(ratio, nominalRatio);
            else if (Math.Abs(ratio - nominalRatio) <= _nominalDetentRadius)
                ratio = nominalRatio;
        }

        SliderPosition = ratio * 100.0;
    }
}
