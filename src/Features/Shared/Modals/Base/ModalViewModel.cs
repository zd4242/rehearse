using ReactiveUI;
using Rehearse.Core;

namespace Rehearse.Features.Shared.Modals.Base;

public class ModalViewModel : ViewModelBase
{
    private bool _isVisible;
    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isVisible, value);
        }
    }

    private object? _content;
    public object? Content
    {
        get => _content;
        set
        {
            this.RaiseAndSetIfChanged(ref _content, value);
        }
    }

    private CornerRadius _overlayCornerRadius;
    public CornerRadius OverlayCornerRadius
    {
        get => _overlayCornerRadius;
        set
        {
            this.RaiseAndSetIfChanged(ref _overlayCornerRadius, value);
        }
    }

    private bool _isResizeGripVisible;
    public bool IsResizeGripVisible
    {
        get => _isResizeGripVisible;
        set
        {
            this.RaiseAndSetIfChanged(ref _isResizeGripVisible, value);
        }
    }

    private double _uiScale = 1.0;
    public double UiScale
    {
        get => _uiScale;
        set
        {
            this.RaiseAndSetIfChanged(ref _uiScale, value);
        }
    }
}