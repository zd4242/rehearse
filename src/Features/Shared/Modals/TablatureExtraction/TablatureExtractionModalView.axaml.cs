using System.Reactive.Disposables;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.ReactiveUI;
using Avalonia.VisualTree;

namespace Rehearse.Features.Shared.Modals.TablatureExtraction;

public partial class TablatureExtractionModalView : ReactiveUserControl<TablatureExtractionModalViewModel>
{
    private const double _minModalWidth = 860;
    private const double _maxModalWidth = 1480;
    private const double _minModalHeight = 560;
    private const double _maxModalHeight = 920;
    private const double _modalOuterMargin = 64;

    private CompositeDisposable? _layoutSubscriptions;

    public TablatureExtractionModalView()
    {
        InitializeComponent();

        StitchedPreviewScrollViewer.AddHandler(
            PointerWheelChangedEvent,
            OnPreviewPointerWheelChanged,
            RoutingStrategies.Tunnel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _layoutSubscriptions?.Dispose();
        _layoutSubscriptions = [];

        // Keep the stitched page image's base 100% size fitted cleanly to the preview host viewport.
        StitchedPreviewHost.GetObservable(BoundsProperty)
            .Subscribe(UpdatePreviewImageFitBounds)
            .DisposeWith(_layoutSubscriptions);

        // Size the modal responsively to ~90% of the logical modal viewport (respecting app UiScale).
        var viewportHost = this.FindAncestorOfType<LayoutTransformControl>()?.Child as Control
                           ?? TopLevel.GetTopLevel(this) as Control;
        if (viewportHost != null)
        {
            viewportHost.GetObservable(BoundsProperty)
                .Subscribe(UpdateResponsiveModalSize)
                .DisposeWith(_layoutSubscriptions);
        }

        if (TopLevel.GetTopLevel(this) is { } topLevel)
        {
            topLevel.KeyDown += OnTopLevelKeyDown;
            Disposable.Create(() => topLevel.KeyDown -= OnTopLevelKeyDown)
                .DisposeWith(_layoutSubscriptions);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _layoutSubscriptions?.Dispose();
        _layoutSubscriptions = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void UpdateResponsiveModalSize(Rect hostBounds)
    {
        if (hostBounds.Width <= 0 || hostBounds.Height <= 0)
            return;

        RootPanel.Width = Math.Clamp(hostBounds.Width - _modalOuterMargin, _minModalWidth, _maxModalWidth);
        RootPanel.Height = Math.Clamp(hostBounds.Height - _modalOuterMargin, _minModalHeight, _maxModalHeight);
    }

    private void UpdatePreviewImageFitBounds(Rect hostBounds)
    {
        if (hostBounds.Width <= 16 || hostBounds.Height <= 16)
            return;

        StitchedPreviewImage.MaxWidth = hostBounds.Width - 16;
        StitchedPreviewImage.MaxHeight = hostBounds.Height - 16;
    }

    private void OnPreviewPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || DataContext is not TablatureExtractionModalViewModel vm)
            return;

        if (e.Delta.Y > 0 && vm.PreviewZoomInCommand.CanExecute(null))
            vm.PreviewZoomInCommand.Execute(null);
        else if (e.Delta.Y < 0 && vm.PreviewZoomOutCommand.CanExecute(null))
            vm.PreviewZoomOutCommand.Execute(null);

        e.Handled = true;
    }

    private void OnTopLevelKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not TablatureExtractionModalViewModel vm || !vm.IsInspectingLine)
            return;

        if (e.Key == Key.Escape)
        {
            vm.CloseLineInspectorCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Left && vm.InspectPreviousLineCommand.CanExecute(null))
        {
            vm.InspectPreviousLineCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Right && vm.InspectNextLineCommand.CanExecute(null))
        {
            vm.InspectNextLineCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnLineInspectorBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is TablatureExtractionModalViewModel vm)
        {
            vm.CloseLineInspectorCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnLineInspectorCardPressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnLineThumbnailPointerEntered(object? sender, PointerEventArgs e)
    {
        if (DataContext is TablatureExtractionModalViewModel vm
            && sender is Control { DataContext: ExtractedLineItemViewModel item })
        {
            vm.HoveredLine = item;
        }
    }

    private void OnLineThumbnailPointerExited(object? sender, PointerEventArgs e)
    {
        if (DataContext is TablatureExtractionModalViewModel vm
            && sender is Control { DataContext: ExtractedLineItemViewModel item }
            && ReferenceEquals(vm.HoveredLine, item))
        {
            vm.HoveredLine = null;
        }
    }
}
