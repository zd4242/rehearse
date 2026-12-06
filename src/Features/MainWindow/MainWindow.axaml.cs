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
        ResizeGrip.PointerPressed += OnResizeGripPressed;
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
        _modalBoundsSync = new CompositeDisposable(
            this.GetObservable(BoundsProperty).Select(_ => Unit.Default)
                .Merge(Observable.FromEventPattern<PixelPointEventArgs>(
                    h => PositionChanged += h, h => PositionChanged -= h)
                    .Select(_ => Unit.Default))
                .Subscribe(_ => SyncModalBounds()));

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
        if (_modalWindow is null) return;
        _modalWindow.Width = ClientSize.Width;
        _modalWindow.Height = ClientSize.Height;
        _modalWindow.Position = Position;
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

    private void OnResizeGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginResizeDrag(WindowEdge.SouthEast, e);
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
        if (DataContext is MainWindowViewModel vm)
            vm.FlushPendingSongState();

        base.OnClosing(e);
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}