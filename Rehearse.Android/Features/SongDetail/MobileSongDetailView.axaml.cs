using Avalonia.Controls.Platform;

namespace Rehearse.Mobile.Features.SongDetail;

public partial class MobileSongDetailView : UserControl
{
    private IInsetsManager? _insetsManager;

    public MobileSongDetailView()
    {
        InitializeComponent();
        TabViewer.SingleTapped += OnTabViewerSingleTapped;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _insetsManager = TopLevel.GetTopLevel(this)?.InsetsManager;
        if (_insetsManager != null)
        {
            _insetsManager.SafeAreaChanged += OnSafeAreaChanged;
            ApplyChromeSafeArea(_insetsManager.SafeAreaPadding);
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
        ApplyChromeSafeArea(e.SafeAreaPadding);

    private void ApplyChromeSafeArea(Thickness safeArea)
    {
        FloatingChromeHost.Padding = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0);
    }

    private void OnTabViewerSingleTapped(object? sender, EventArgs e)
    {
        if (DataContext is MobileSongDetailViewModel vm)
            vm.ToggleChrome();
    }
}
