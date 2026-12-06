using System.Diagnostics;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ReactiveUI;
using Rehearse.Core;
using Rehearse.Features.Shared.Modals.Base;
using Rehearse.Services.Contracts;

namespace Rehearse.Features.MainWindow;

public partial class MainWindow : Window
{
    private readonly PathIcon? _maximizeIcon;
    private readonly ZoomCornerHold _zoomHold;
    private IDisposable? _zoomSubscription;
    private ModalWindow? _modalWindow;
    private IDisposable? _modalBoundsSync;

    public MainWindow()
    {
        InitializeComponent();

#if DEBUG
        this.AttachDevTools();
#endif

        _maximizeIcon = this.FindControl<PathIcon>("MaximizeIcon");
        UpdateMaximizeRestoreButton();

        this.GetObservable(WindowStateProperty)
            .Subscribe(x => UpdateMaximizeRestoreButton());

        ZoomStepper.PointerWheelChanged += OnZoomStepperWheel;
        _zoomHold = new ZoomCornerHold(ZoomCorner, ZoomStepper);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _zoomSubscription?.Dispose();
        _zoomSubscription = DataContext is MainWindowViewModel vm
            ? vm.WhenAnyValue(v => v.UiScale).Subscribe(_zoomHold.ZoomChanged)
            : null;
    }

    /// <summary>Over the title bar's zoom buttons the wheel zooms without Ctrl.</summary>
    private void OnZoomStepperWheel(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;
        if (e.Delta.Y > 0)
            vm.ZoomInCommand.Execute().Subscribe();
        else if (e.Delta.Y < 0)
            vm.ZoomOutCommand.Execute().Subscribe();
        e.Handled = true;
    }

    public MainWindow(IModalService modalService) : this()
    {
        modalService.ShowModalObservable.Subscribe(ShowModalWindow);
        modalService.CloseModalObservable.Subscribe(_ => CloseModalWindow());
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // With the client area extended over the chrome, the native window reports a larger client size
        // while it's being shown, when Avalonia doesn't yet copy it to Width/Height. Layout then measures
        // at Width but arranges at ClientSize, and once Width catches up Avalonia can skip re-arranging
        // controls whose desired size changed (e.g. the song grid squeezed into its viewport).
        if (change.Property == ClientSizeProperty)
        {
            var clientSize = change.GetNewValue<Size>();
            if (Width != clientSize.Width)
                SetCurrentValue(WidthProperty, clientSize.Width);
            if (Height != clientSize.Height)
                SetCurrentValue(HeightProperty, clientSize.Height);
        }
    }

    private void ShowModalWindow(ViewModelBase content)
    {
        var modalVm = new ModalViewModel();
        _modalWindow = new ModalWindow { DataContext = modalVm };

        SyncModalBounds();

        void OnLayoutUpdated(object? sender, EventArgs e) => SyncModalBounds();
        void OnPositionChanged(object? sender, PixelPointEventArgs e) => SyncModalBounds();
        void OnScalingChanged(object? sender, EventArgs e) => SyncModalBounds();

        MainContentPanel.LayoutUpdated += OnLayoutUpdated;
        PositionChanged += OnPositionChanged;
        ScalingChanged += OnScalingChanged;

        var syncDisposables = new CompositeDisposable(
            Disposable.Create(() =>
            {
                MainContentPanel.LayoutUpdated -= OnLayoutUpdated;
                PositionChanged -= OnPositionChanged;
                ScalingChanged -= OnScalingChanged;
            }),
            this.GetObservable(WindowStateProperty).Subscribe(_ => SyncModalBounds()));

        if (DataContext is MainWindowViewModel mainVm)
        {
            syncDisposables.Add(
                mainVm.WhenAnyValue(x => x.UiScale)
                    .Subscribe(scale => modalVm.UiScale = scale));
        }

        _modalBoundsSync = syncDisposables;

        _modalWindow.Show(this);

        // Set content after the window is shown so the enter animation plays correctly.
        Dispatcher.UIThread.Post(() =>
        {
            modalVm.Content = content;
            modalVm.IsVisible = true;
        });
    }

    private void CloseModalWindow()
    {
        _modalBoundsSync?.Dispose();
        _modalBoundsSync = null;
        _modalWindow?.CloseIntentionally();
        _modalWindow = null;
    }

    private void SyncModalBounds()
    {
        if (_modalWindow is null || WindowState == WindowState.Minimized)
            return;

        var contentBounds = MainContentPanel.Bounds;
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
            return;

        var topLeft = MainContentPanel.PointToScreen(default);
        var bottomRight = MainContentPanel.PointToScreen(new Point(contentBounds.Width, contentBounds.Height));
        var scaling = DesktopScaling;
        var width = Math.Max(0, (bottomRight.X - topLeft.X) / scaling);
        var height = Math.Max(0, (bottomRight.Y - topLeft.Y) / scaling);

        if (_modalWindow.Position != topLeft)
            _modalWindow.Position = topLeft;
        if (Math.Abs(_modalWindow.Width - width) > 0.01)
            _modalWindow.Width = width;
        if (Math.Abs(_modalWindow.Height - height) > 0.01)
            _modalWindow.Height = height;

        if (_modalWindow.DataContext is ModalViewModel modalVm)
        {
            modalVm.OverlayCornerRadius = GetModalOverlayCornerRadius();
            modalVm.IsResizeGripVisible = WindowState == WindowState.Normal;
            if (DataContext is MainWindowViewModel mainVm)
                modalVm.UiScale = mainVm.UiScale;
        }
    }

    private CornerRadius GetModalOverlayCornerRadius()
    {
        // Windows 11 DWM rounds non-maximized top-level windows with an 8 DIP radius;
        // match the bottom corners so the borderless modal backdrop doesn't extend past them.
        if (WindowState == WindowState.Normal && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            return new CornerRadius(0, 0, 8, 8);

        return new CornerRadius(0);
    }

    private void UpdateMaximizeRestoreButton()
    {
        if (_maximizeIcon != null)
        {
            if (WindowState == WindowState.Maximized)
            {
                _maximizeIcon.Data = Avalonia.Media.Geometry.Parse(
                    "M4,8H8V4H20V16H16V20H4V8M16,8V14H18V6H10V8H16M6,12V18H14V12H6Z");
            }
            else
            {
                _maximizeIcon.Data = Avalonia.Media.Geometry.Parse(
                    "M4,4H20V20H4V4M6,8V18H18V8H6Z");
            }
        }

        ResizeGrip.IsVisible = WindowState == WindowState.Normal;
    }

    private void Window_FocusChanged(object? sender, RoutedEventArgs e)
    {
        var element = e.Source as IInputElement;
        var eventName = e.RoutedEvent?.Name;
        var visualElement = element as Visual;
        var currentFocus = visualElement != null ? FocusManager?.GetFocusedElement() : null;

        Debug.WriteLine($"Focus Changed: Event={eventName}, Source={element?.GetType().Name}, Name={((element as StyledElement)?.Name) ?? "null"}");

        if (e is GotFocusEventArgs gotFocusArgs)
        {
            Debug.WriteLine($"  NavigationMethod: {gotFocusArgs.NavigationMethod}, KeyModifiers: {gotFocusArgs.KeyModifiers}");
        }

        Debug.WriteLine($"  Current Window Focus: {currentFocus?.GetType().Name}, Name={((currentFocus as StyledElement)?.Name) ?? "null"}");
        Debug.WriteLine("---");
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleBarDoubleTapped(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void MinimizeButton_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeRestoreButton_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _modalBoundsSync?.Dispose();
        _modalBoundsSync = null;

        if (DataContext is MainWindowViewModel vm)
            vm.FlushPendingSongState();

        base.OnClosing(e);
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}