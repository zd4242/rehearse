using Rehearse.Mobile.Services;

namespace Rehearse.Mobile.Features.SongDetail;

public partial class MobileSongDetailView : UserControl
{
    private IMobilePlatformServices? _platformServices;

    public MobileSongDetailView()
    {
        InitializeComponent();
        TabViewer.SingleTapped += OnTabViewerSingleTapped;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _platformServices = MobileApp.PlatformServices;
        if (_platformServices != null)
        {
            _platformServices.SafeAreaInsetsChanged += OnSafeAreaChanged;
            ApplyChromeSafeArea(_platformServices.SafeAreaInsets);
        }

        UpdateOrientationLayout();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_platformServices != null)
        {
            _platformServices.SafeAreaInsetsChanged -= OnSafeAreaChanged;
            _platformServices = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoundsProperty)
            UpdateOrientationLayout();
    }

    private void OnSafeAreaChanged(Thickness safeArea) => ApplyChromeSafeArea(safeArea);

    private void ApplyChromeSafeArea(Thickness safeArea)
    {
        FloatingChromeHost.Padding = new Thickness(safeArea.Left, safeArea.Top, safeArea.Right, 0);
    }

    private void UpdateOrientationLayout()
    {
        var isLandscape = Bounds.Width > Bounds.Height && Bounds.Width > 0;
        var hasMultipleTabs = DataContext is MobileSongDetailViewModel { HasMultipleTabs: true };

        InlineTabsHost.IsVisible = isLandscape && hasMultipleTabs;
        PortraitTabsHost.IsVisible = !isLandscape && hasMultipleTabs;
    }

    private void OnTabViewerSingleTapped(object? sender, EventArgs e)
    {
        if (DataContext is MobileSongDetailViewModel vm)
            vm.ToggleChrome();
    }
}
