using Avalonia.Input;
using Avalonia.Media;
using System.Globalization;

namespace Rehearse.Features.Shared.MediaControls;

/// <summary>
/// DAW-style scrubbable playback speed readout for the center of the speed stepper capsule:
///   1. Horizontal click-and-drag to scrub speed (right increases, left decreases; Shift for 0.01x fine steps)
///   2. Double-click to reset to 1.00x
/// </summary>
public sealed class ScrubbableSpeedControl : Control
{
    public static readonly StyledProperty<double> PlaybackRateProperty =
        AvaloniaProperty.Register<ScrubbableSpeedControl, double>(nameof(PlaybackRate), SpeedScrubMath.DefaultRate);

    public static readonly StyledProperty<bool> SupportsFineAdjustmentProperty =
        AvaloniaProperty.Register<ScrubbableSpeedControl, bool>(nameof(SupportsFineAdjustment));

    public static readonly StyledProperty<double> MaxPlaybackRateProperty =
        AvaloniaProperty.Register<ScrubbableSpeedControl, double>(
            nameof(MaxPlaybackRate),
            defaultValue: PlaybackDefaults.NominalMaxPlaybackRate);

    public double PlaybackRate
    {
        get => GetValue(PlaybackRateProperty);
        set => SetValue(PlaybackRateProperty, value);
    }

    public bool SupportsFineAdjustment
    {
        get => GetValue(SupportsFineAdjustmentProperty);
        set => SetValue(SupportsFineAdjustmentProperty, value);
    }

    public double MaxPlaybackRate
    {
        get => GetValue(MaxPlaybackRateProperty);
        set => SetValue(MaxPlaybackRateProperty, value);
    }

    public event EventHandler<double>? RateChanged;

    private const double _dragStartThresholdPx = 3.0;

    private static readonly IBrush _defaultTickBrush = new SolidColorBrush(Color.FromArgb(90, 240, 236, 232));

    private bool _isPointerDown;
    private bool _isDragging;
    private Point _pressPoint;
    private double _lastDragX;
    private double _accumulatedRate;
    private double _displayedRate = SpeedScrubMath.DefaultRate;
    private double _lastEmittedRate;

    static ScrubbableSpeedControl()
    {
        AffectsRender<ScrubbableSpeedControl>(PlaybackRateProperty, MaxPlaybackRateProperty);
    }

    public ScrubbableSpeedControl()
    {
        Focusable = false;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == PlaybackRateProperty && !_isDragging)
        {
            _displayedRate = PlaybackRate;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var isActive = _isDragging || IsPointerOver;

        // Subtle background feedback on hover or active drag (hit-test surface is always filled)
        var bg = _isDragging
            ? CapsuleBarRenderer.ActiveBg
            : IsPointerOver
                ? CapsuleBarRenderer.HoverBg
                : Brushes.Transparent;
        context.FillRectangle(bg, bounds);

        var maxRate = MaxPlaybackRate;
        var hasBoostZone = maxRate > PlaybackDefaults.NominalMaxPlaybackRate;
        var nominalRatio = hasBoostZone ? PlaybackDefaults.NominalPlaybackRateBarRatio : 1.0;

        // Subtle bottom progress track showing current rate across [MinPlaybackRate, MaxPlaybackRate]
        var fillRatio = SpeedScrubMath.NormalizeRate(_displayedRate, maxRate: maxRate);
        if (hasBoostZone && fillRatio > nominalRatio)
            CapsuleBarRenderer.DrawBoostGlow(context, bounds, fillRatio, nominalRatio, _isDragging, IsPointerOver);

        CapsuleBarRenderer.DrawBoostBottomBar(context, bounds, fillRatio, nominalRatio, hasBoostZone, isActive);

        // Reference tick at 1.00x
        var barY = bounds.Height - CapsuleBarRenderer.BarHeight;
        var defaultX = bounds.Width * SpeedScrubMath.NormalizeRate(SpeedScrubMath.DefaultRate, maxRate: maxRate);
        context.FillRectangle(_defaultTickBrush, new Rect(defaultX - 0.5, barY - 1, 1, CapsuleBarRenderer.BarHeight + 1));

        // Reference tick at normal max (2.00x) when boosted speeds are available
        if (hasBoostZone)
            CapsuleBarRenderer.DrawNominalTick(context, bounds, nominalRatio, isActive);

        // Centered speed readout
        var label = string.Format(CultureInfo.CurrentCulture, "{0:N2}x", _displayedRate);
        CapsuleBarRenderer.DrawCenteredReadout(context, bounds, label);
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

        if (e.ClickCount == 2)
        {
            _isPointerDown = false;
            _isDragging = false;
            _displayedRate = SpeedScrubMath.DefaultRate;
            InvalidateVisual();
            RateChanged?.Invoke(this, SpeedScrubMath.DefaultRate);
            e.Handled = true;
            return;
        }

        _isPointerDown = true;
        _isDragging = false;
        _pressPoint = e.GetPosition(this);
        _lastDragX = _pressPoint.X;
        _accumulatedRate = Math.Clamp(PlaybackRate, PlaybackDefaults.MinPlaybackRate, MaxPlaybackRate);
        _lastEmittedRate = _accumulatedRate;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isPointerDown)
            return;

        var pos = e.GetPosition(this);
        if (!_isDragging)
        {
            if (Math.Abs(pos.X - _pressPoint.X) < _dragStartThresholdPx)
                return;

            _isDragging = true;
            _lastDragX = pos.X;
            InvalidateVisual();
            return;
        }

        var dx = pos.X - _lastDragX;
        _lastDragX = pos.X;
        if (Math.Abs(dx) < 1e-6)
            return;

        var isFine = SupportsFineAdjustment && e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var maxRate = MaxPlaybackRate;
        _accumulatedRate = SpeedScrubMath.AdvanceAccumulator(_accumulatedRate, dx, isFine, maxRate: maxRate);
        var snapped = SpeedScrubMath.SnapRate(_accumulatedRate, isFine, maxRate: maxRate);

        if (Math.Abs(snapped - _lastEmittedRate) >= 1e-6)
        {
            _lastEmittedRate = snapped;
            _displayedRate = snapped;
            InvalidateVisual();
            RateChanged?.Invoke(this, snapped);
        }

        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isPointerDown)
            return;

        _isPointerDown = false;
        _isDragging = false;
        e.Pointer.Capture(null);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_isPointerDown)
            return;

        _isPointerDown = false;
        _isDragging = false;
        InvalidateVisual();
    }
}
