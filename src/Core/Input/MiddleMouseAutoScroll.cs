using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Rehearse.Core.Input;

/// <summary>
/// Attached behavior that enables hold-middle-mouse browser-style panning on any
/// <see cref="ScrollViewer"/> or control whose template hosts a <see cref="ScrollViewer"/>
/// (such as <see cref="ListBox"/>).
/// </summary>
public static class MiddleMouseAutoScroll
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEnabled", typeof(MiddleMouseAutoScroll));

    private static readonly AttachedProperty<IDisposable?> _attachmentProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("Attachment", typeof(MiddleMouseAutoScroll));

    static MiddleMouseAutoScroll()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(Control element) => element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Control element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        control.GetValue(_attachmentProperty)?.Dispose();
        control.SetValue(_attachmentProperty, null);

        if (args.NewValue is not true)
            return;

        if (control is ScrollViewer scrollViewer)
        {
            control.SetValue(_attachmentProperty, new ScrollViewerController(scrollViewer));
            return;
        }

        control.SetValue(_attachmentProperty, new TemplatedHostAttachment(control));
    }

    private sealed class TemplatedHostAttachment : IDisposable
    {
        private readonly Control _host;
        private ScrollViewerController? _controller;
        private bool _disposed;

        public TemplatedHostAttachment(Control host)
        {
            _host = host;

            if (_host is TemplatedControl templated)
                templated.TemplateApplied += OnTemplateApplied;

            _host.Loaded += OnLoaded;
            TryAttach();
        }

        private void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
        {
            TryAttach();
        }

        private void OnLoaded(object? sender, RoutedEventArgs e)
        {
            TryAttach();
        }

        private void TryAttach()
        {
            if (_disposed || _controller != null)
                return;

            var scrollViewer = _host.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (scrollViewer == null)
                return;

            _controller = new ScrollViewerController(scrollViewer);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_host is TemplatedControl templated)
                templated.TemplateApplied -= OnTemplateApplied;

            _host.Loaded -= OnLoaded;
            _controller?.Dispose();
            _controller = null;
        }
    }

    private sealed class ScrollViewerController : IDisposable
    {
        private const double _firstFrameMs = 16.0;
        private const double _maxFrameStepMs = 50.0;
        private const double _scrollableEpsilon = 0.5;

        private readonly ScrollViewer _scrollViewer;
        private bool _isAutoScrolling;
        private bool _allowHorizontal;
        private bool _allowVertical;
        private Point _origin;
        private Point _pointer;
        private Cursor? _previousCursor;
        private bool _frameRequested;
        private bool _hasLastFrame;
        private TimeSpan _lastFrameTime;
        private AdornerLayer? _adornerLayer;
        private AutoScrollIndicatorAdorner? _adorner;
        private bool _disposed;

        public ScrollViewerController(ScrollViewer scrollViewer)
        {
            _scrollViewer = scrollViewer;

            // Ensure empty areas inside the ScrollViewer remain hit-testable for middle clicks.
            if (_scrollViewer.Background is null)
                _scrollViewer.SetCurrentValue(TemplatedControl.BackgroundProperty, Brushes.Transparent);

            _scrollViewer.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            _scrollViewer.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
            _scrollViewer.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
            _scrollViewer.AddHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
            _scrollViewer.DetachedFromVisualTree += OnDetachedFromVisualTree;
        }

        private Vector CurrentVelocity =>
            AutoScrollMath.ComputeVelocityPxPerSecond(_origin, _pointer, _allowHorizontal, _allowVertical);

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (_isAutoScrolling)
                return;

            var point = e.GetCurrentPoint(_scrollViewer);
            if (!point.Properties.IsMiddleButtonPressed)
                return;

            var maxOffsetX = Math.Max(0, _scrollViewer.Extent.Width - _scrollViewer.Viewport.Width);
            var maxOffsetY = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);

            var allowHorizontal = maxOffsetX > _scrollableEpsilon
                && _scrollViewer.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled;
            var allowVertical = maxOffsetY > _scrollableEpsilon
                && _scrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;

            if (!allowHorizontal && !allowVertical)
                return;

            BeginAutoScroll(point.Position, e.Pointer, allowHorizontal, allowVertical);
            e.Handled = true;
        }

        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_isAutoScrolling)
                return;

            _pointer = e.GetPosition(_scrollViewer);
            if (CurrentVelocity != default)
                RequestFrame();
        }

        private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_isAutoScrolling)
                return;

            if (!e.GetCurrentPoint(_scrollViewer).Properties.IsMiddleButtonPressed)
            {
                StopAutoScroll(e.Pointer);
                e.Handled = true;
            }
        }

        private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (_isAutoScrolling)
                StopAutoScroll();
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            StopAutoScroll();
        }

        private void BeginAutoScroll(Point origin, IPointer pointer, bool allowHorizontal, bool allowVertical)
        {
            _isAutoScrolling = true;
            _allowHorizontal = allowHorizontal;
            _allowVertical = allowVertical;
            _origin = origin;
            _pointer = origin;
            _hasLastFrame = false;

            _previousCursor = _scrollViewer.Cursor;
            _scrollViewer.Cursor = AutoScrollIndicator.CursorForAxes(allowHorizontal, allowVertical);

            _adornerLayer = AdornerLayer.GetAdornerLayer(_scrollViewer);
            if (_adornerLayer != null)
            {
                _adorner = new AutoScrollIndicatorAdorner(origin, allowHorizontal, allowVertical);
                AdornerLayer.SetAdornedElement(_adorner, _scrollViewer);
                AdornerLayer.SetIsClipEnabled(_adorner, false);
                _adornerLayer.Children.Add(_adorner);
            }

            pointer.Capture(_scrollViewer);
        }

        private void StopAutoScroll(IPointer? pointer = null)
        {
            if (!_isAutoScrolling)
                return;

            _isAutoScrolling = false;
            _hasLastFrame = false;
            _scrollViewer.Cursor = _previousCursor;
            _previousCursor = null;

            if (_adorner != null && _adornerLayer != null)
                _adornerLayer.Children.Remove(_adorner);

            _adorner = null;
            _adornerLayer = null;

            pointer?.Capture(null);
        }

        private void RequestFrame()
        {
            if (_frameRequested || !_isAutoScrolling)
                return;

            if (TopLevel.GetTopLevel(_scrollViewer) is not { } topLevel)
                return;

            _frameRequested = true;
            topLevel.RequestAnimationFrame(OnFrame);
        }

        private void OnFrame(TimeSpan frameTime)
        {
            _frameRequested = false;
            if (!_isAutoScrolling || _disposed)
                return;

            var velocity = CurrentVelocity;
            if (velocity == default)
            {
                _hasLastFrame = false;
                return;
            }

            var elapsedMs = _hasLastFrame
                ? Math.Clamp((frameTime - _lastFrameTime).TotalMilliseconds, 0, _maxFrameStepMs)
                : _firstFrameMs;

            _lastFrameTime = frameTime;
            _hasLastFrame = true;

            var elapsedSeconds = elapsedMs / 1000.0;
            var maxOffsetX = Math.Max(0, _scrollViewer.Extent.Width - _scrollViewer.Viewport.Width);
            var maxOffsetY = Math.Max(0, _scrollViewer.Extent.Height - _scrollViewer.Viewport.Height);

            var nextX = Math.Clamp(_scrollViewer.Offset.X + velocity.X * elapsedSeconds, 0, maxOffsetX);
            var nextY = Math.Clamp(_scrollViewer.Offset.Y + velocity.Y * elapsedSeconds, 0, maxOffsetY);

            _scrollViewer.Offset = new Vector(nextX, nextY);

            if (_isAutoScrolling && CurrentVelocity != default)
                RequestFrame();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            StopAutoScroll();

            _scrollViewer.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            _scrollViewer.RemoveHandler(InputElement.PointerMovedEvent, OnPointerMoved);
            _scrollViewer.RemoveHandler(InputElement.PointerReleasedEvent, OnPointerReleased);
            _scrollViewer.RemoveHandler(InputElement.PointerCaptureLostEvent, OnPointerCaptureLost);
            _scrollViewer.DetachedFromVisualTree -= OnDetachedFromVisualTree;
        }
    }

    private sealed class AutoScrollIndicatorAdorner : Control
    {
        private readonly Point _origin;
        private readonly bool _allowHorizontal;
        private readonly bool _allowVertical;

        public AutoScrollIndicatorAdorner(Point origin, bool allowHorizontal, bool allowVertical)
        {
            _origin = origin;
            _allowHorizontal = allowHorizontal;
            _allowVertical = allowVertical;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            AutoScrollIndicator.Draw(context, _origin, _allowHorizontal, _allowVertical);
        }
    }
}
