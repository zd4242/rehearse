using Avalonia.Input;
using Avalonia.Layout;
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

    public event EventHandler<double>? RateChanged;

    private const double _dragStartThresholdPx = 3.0;
    private const double _barHeight = 2.0;

    private static readonly IBrush _hoverBg = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
    private static readonly IBrush _activeBg = new SolidColorBrush(Color.FromArgb(60, 196, 132, 58));
    private static readonly IBrush _barTrackBrush = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
    private static readonly IBrush _barFillBrush = new SolidColorBrush(Color.FromArgb(140, 196, 132, 58));
    private static readonly IBrush _barFillActiveBrush = new SolidColorBrush(Color.FromArgb(220, 214, 152, 76));
    private static readonly IBrush _defaultTickBrush = new SolidColorBrush(Color.FromArgb(90, 240, 236, 232));
    private static readonly IBrush _textBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xEC, 0xE8));

    private bool _isPointerDown;
    private bool _isDragging;
    private Point _pressPoint;
    private double _lastDragX;
    private double _accumulatedRate;
    private double _displayedRate = SpeedScrubMath.DefaultRate;
    private double _lastEmittedRate;

    static ScrubbableSpeedControl()
    {
        AffectsRender<ScrubbableSpeedControl>(PlaybackRateProperty);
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

        // Subtle background feedback on hover or active drag (hit-test surface is always filled)
        var bg = _isDragging
            ? _activeBg
            : IsPointerOver
                ? _hoverBg
                : Brushes.Transparent;
        context.FillRectangle(bg, bounds);

        // Subtle bottom progress track showing current rate across [MinPlaybackRate, MaxPlaybackRate]
        var barY = bounds.Height - _barHeight;
        var trackRect = new Rect(0, barY, bounds.Width, _barHeight);
        context.FillRectangle(_barTrackBrush, trackRect);

        var fillRatio = SpeedScrubMath.NormalizeRate(_displayedRate);
        if (fillRatio > 0)
        {
            var fillRect = new Rect(0, barY, bounds.Width * fillRatio, _barHeight);
            context.FillRectangle(_isDragging || IsPointerOver ? _barFillActiveBrush : _barFillBrush, fillRect);
        }

        // Reference tick at 1.00x
        var defaultX = bounds.Width * SpeedScrubMath.NormalizeRate(SpeedScrubMath.DefaultRate);
        context.FillRectangle(_defaultTickBrush, new Rect(defaultX - 0.5, barY - 1, 1, _barHeight + 1));

        // Centered speed readout
        var label = string.Format(CultureInfo.CurrentCulture, "{0:N2}x", _displayedRate);
        var formatted = new FormattedText(
            label,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold),
            12,
            _textBrush);

        var textOrigin = new Point(
            (bounds.Width - formatted.Width) / 2.0,
            (bounds.Height - formatted.Height) / 2.0 - 0.5);
        context.DrawText(formatted, textOrigin);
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
        _accumulatedRate = Math.Clamp(PlaybackRate, PlaybackDefaults.MinPlaybackRate, PlaybackDefaults.MaxPlaybackRate);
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
        _accumulatedRate = SpeedScrubMath.AdvanceAccumulator(_accumulatedRate, dx, isFine);
        var snapped = SpeedScrubMath.SnapRate(_accumulatedRate, isFine);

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
