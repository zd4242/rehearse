using System.Reactive.Disposables;
using Avalonia.Controls.Platform;
using ReactiveUI;
using Rehearse.Mobile.Services;

namespace Rehearse.Mobile.Features;

public partial class MobileMainView : UserControl
{
    private IMobilePlatformServices? _platformServices;
    private Thickness _lastSafeArea;
    private readonly SerialDisposable _vmSub = new();

    public MobileMainView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (DataContext is MobileMainViewModel vm)
        {
            _vmSub.Disposable = vm.WhenAnyValue(x => x.IsFullBleedView)
                .Subscribe(_ => ApplySafeArea(_lastSafeArea));
        }
        else
        {
            _vmSub.Disposable = Disposable.Empty;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (TopLevel.GetTopLevel(this)?.InsetsManager is { } insetsManager)
            insetsManager.DisplayEdgeToEdge = true;

        _platformServices = MobileApp.PlatformServices;
        if (_platformServices != null)
        {
            _platformServices.SafeAreaInsetsChanged += OnSafeAreaChanged;
            ApplySafeArea(_platformServices.SafeAreaInsets);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_platformServices != null)
        {
            _platformServices.SafeAreaInsetsChanged -= OnSafeAreaChanged;
            _platformServices = null;
        }

        _vmSub.Disposable = Disposable.Empty;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnSafeAreaChanged(Thickness safeArea) => ApplySafeArea(safeArea);

    private void ApplySafeArea(Thickness safeArea)
    {
        _lastSafeArea = safeArea;

        if (DataContext is MobileMainViewModel { IsFullBleedView: true })
        {
            SafeAreaHost.Margin = new Thickness(0);
            return;
        }

        // Keep the status/nav bar region painted with TitleBarBackground while content sits safely inside.
        SafeAreaHost.Margin = safeArea;
    }
}
