using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Rehearse.Features.Shared.MediaControls.Timeline;

/// <summary>
/// Stationary DAW-style scrubbable timecode pill supporting three fine-tuning gestures:
///   1. Mouse wheel (±0.05s, Shift ±0.01s, Ctrl ±0.25s)
///   2. Horizontal click-and-drag micro-scrubbing (0.01s/px, Shift 0.002s/px)
///   3. Click without dragging to type an exact timestamp inline
/// </summary>
public sealed class ScrubbableTimecodeControl : UserControl
{
    public static readonly StyledProperty<TimeSpan?> TimeProperty =
        AvaloniaProperty.Register<ScrubbableTimecodeControl, TimeSpan?>(nameof(Time));

    public static readonly StyledProperty<bool> IsLockedProperty =
        AvaloniaProperty.Register<ScrubbableTimecodeControl, bool>(nameof(IsLocked));

    public TimeSpan? Time
    {
        get => GetValue(TimeProperty);
        set => SetValue(TimeProperty, value);
    }

    public bool IsLocked
    {
        get => GetValue(IsLockedProperty);
        set => SetValue(IsLockedProperty, value);
    }

    public event EventHandler<double>? WheelDeltaRequested;
    public event EventHandler? DragStarted;
    public event EventHandler<double>? DragDeltaRequested;
    public event EventHandler? DragCompleted;
    public event EventHandler<TimeSpan>? DirectTimeCommitted;

    private const double _dragStartThresholdPx = 3.0;
    private const double _dragSecondsPerPx = 0.01;
    private const double _fineDragSecondsPerPx = 0.002;
    private const double _normalWheelStepSec = 0.05;
    private const double _fineWheelStepSec = 0.01;
    private const double _coarseWheelStepSec = 0.25;

    private static readonly IBrush _hoverBg = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
    private static readonly IBrush _activeBg = new SolidColorBrush(Color.FromArgb(65, 196, 132, 58));
    private static readonly IBrush _normalFg = new SolidColorBrush(Color.FromRgb(0xF0, 0xEC, 0xE8));
    private static readonly IBrush _lockedFg = new SolidColorBrush(Color.FromRgb(0x8E, 0x88, 0x83));

    private readonly Border _pillBorder;
    private readonly TextBlock _displayText;
    private readonly TextBox _editBox;

    private bool _isPointerDown;
    private bool _isDragging;
    private bool _isEditing;
    private Point _pressPoint;
    private double _lastDragX;

    public ScrubbableTimecodeControl()
    {
        Focusable = false;

        _displayText = new TextBlock
        {
            Text = "--:--",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = _normalFg,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            MinWidth = 46,
            TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false,
        };

        _editBox = new TextBox
        {
            IsVisible = false,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(3, 0),
            MinHeight = 18,
            Height = 20,
            MinWidth = 54,
            Width = 58,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
        };
        _editBox.KeyDown += OnEditBoxKeyDown;
        _editBox.LostFocus += OnEditBoxLostFocus;

        var contentPanel = new Panel();
        contentPanel.Children.Add(_displayText);
        contentPanel.Children.Add(_editBox);

        _pillBorder = new Border
        {
            Background = Brushes.Transparent,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 2),
            Child = contentPanel,
        };

        Content = _pillBorder;
        UpdateCursorAndForeground();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TimeProperty)
        {
            _displayText.Text = Time.HasValue
                ? TimecodeParser.FormatPrecise(Time.Value)
                : "--:--";
        }
        else if (change.Property == IsLockedProperty)
        {
            if (IsLocked && _isEditing)
                CancelEditing();

            UpdateCursorAndForeground();
        }
    }

    private void UpdateCursorAndForeground()
    {
        _displayText.Foreground = IsLocked ? _lockedFg : _normalFg;
        Cursor = IsLocked
            ? Cursor.Default
            : new Cursor(StandardCursorType.SizeWestEast);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (!IsLocked && !_isEditing && !_isDragging)
            _pillBorder.Background = _hoverBg;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_isDragging && !_isEditing)
            _pillBorder.Background = Brushes.Transparent;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (IsLocked || _isEditing || e.Delta.Y == 0)
            return;

        var step = _normalWheelStepSec;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            step = _fineWheelStepSec;
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            step = _coarseWheelStepSec;

        var delta = e.Delta.Y > 0 ? step : -step;
        WheelDeltaRequested?.Invoke(this, delta);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsLocked || _isEditing)
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _isPointerDown = true;
        _isDragging = false;
        _pressPoint = e.GetPosition(this);
        _lastDragX = _pressPoint.X;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isPointerDown || IsLocked)
            return;

        var pos = e.GetPosition(this);
        if (!_isDragging)
        {
            if (Math.Abs(pos.X - _pressPoint.X) < _dragStartThresholdPx)
                return;

            _isDragging = true;
            _lastDragX = pos.X;
            _pillBorder.Background = _activeBg;
            DragStarted?.Invoke(this, EventArgs.Empty);
            return;
        }

        var dx = pos.X - _lastDragX;
        _lastDragX = pos.X;
        if (Math.Abs(dx) < 1e-6)
            return;

        var sensitivity = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            ? _fineDragSecondsPerPx
            : _dragSecondsPerPx;

        DragDeltaRequested?.Invoke(this, dx * sensitivity);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isPointerDown)
            return;

        bool wasDragging = _isDragging;
        _isPointerDown = false;
        _isDragging = false;
        e.Pointer.Capture(null);
        _pillBorder.Background = IsPointerOver && !IsLocked ? _hoverBg : Brushes.Transparent;
        e.Handled = true;

        if (wasDragging)
        {
            DragCompleted?.Invoke(this, EventArgs.Empty);
        }
        else if (!IsLocked)
        {
            BeginEditing();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_isPointerDown)
            return;

        bool wasDragging = _isDragging;
        _isPointerDown = false;
        _isDragging = false;
        _pillBorder.Background = Brushes.Transparent;

        if (wasDragging)
            DragCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void BeginEditing()
    {
        _isEditing = true;
        _displayText.IsVisible = false;
        _pillBorder.Background = Brushes.Transparent;
        _editBox.Text = Time.HasValue ? TimecodeParser.FormatPrecise(Time.Value) : "0:00.00";
        _editBox.IsVisible = true;
        Cursor = Cursor.Default;

        Dispatcher.UIThread.Post(() =>
        {
            if (!_isEditing)
                return;

            _editBox.Focus();
            _editBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void CommitEditing()
    {
        if (!_isEditing)
            return;

        var text = _editBox.Text;
        ExitEditMode();

        if (TimecodeParser.TryParse(text, out var parsed))
            DirectTimeCommitted?.Invoke(this, parsed);
    }

    private void CancelEditing()
    {
        if (!_isEditing)
            return;

        ExitEditMode();
    }

    private void ExitEditMode()
    {
        _isEditing = false;
        _editBox.IsVisible = false;
        _displayText.IsVisible = true;
        UpdateCursorAndForeground();
    }

    private void OnEditBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitEditing();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelEditing();
        }
    }

    private void OnEditBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_isEditing)
            CommitEditing();
    }
}
