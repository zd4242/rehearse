using System.Reactive.Disposables;
using Avalonia.Controls.Platform;
using ReactiveUI;

namespace Rehearse.Mobile.Features;

public partial class MobileMainView : UserControl
{
    private IInsetsManager? _insetsManager;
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

        _vmSub.Disposable = Disposable.Empty;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) =>
        ApplySafeArea(e.SafeAreaPadding);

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
