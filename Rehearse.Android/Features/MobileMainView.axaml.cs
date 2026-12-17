using Avalonia.Controls.Platform;

namespace Rehearse.Mobile.Features;

public partial class MobileMainView : UserControl
{
    private IInsetsManager? _insetsManager;

    public MobileMainView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _insetsManager = TopLevel.GetTopLevel(this)?.InsetsManager;
        if (_insetsManager != null)
        {
            _insetsManager.DisplayEdgeToEdge = true;
            _insetsManager.SafeAreaChanged += OnSafeAreaChanged;
            ApplySafeArea(_insetsManager.SafeAreaPadding);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_insetsManager != null)
        {
            _insetsManager.SafeAreaChanged -= OnSafeAreaChanged;
            _insetsManager = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) =>
        ApplySafeArea(e.SafeAreaPadding);

    private void ApplySafeArea(Thickness safeArea)
    {
        // Keep the status/nav bar region painted with TitleBarBackground while content sits safely inside.
        SafeAreaHost.Margin = safeArea;
    }
}
