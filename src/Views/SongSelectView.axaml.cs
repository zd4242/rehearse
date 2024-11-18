using System.Reactive.Linq;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace SongLibrary.Views;

public partial class SongSelectView : UserControl
{
    private const string SearchBoxName = "SearchBox";
    private IDisposable? _keyDownHandler;
    private IDisposable? _pointerPressedHandler;
    private TextBox? _searchBox;

    public static readonly DirectProperty<SongSelectView, int> ColumnCountProperty =
        AvaloniaProperty.RegisterDirect<SongSelectView, int>(
            nameof(ColumnCount),
            o => o.ColumnCount,
            (o, v) => o.ColumnCount = v);

    private int _columnCount = 4; // Default column count
    public int ColumnCount
    {
        get => _columnCount;
        private set => SetAndRaise(ColumnCountProperty, ref _columnCount, value);
    }

    public SongSelectView()
    {
        InitializeComponent();

        this.GetObservable(BoundsProperty)
            .Subscribe(_ => UpdateGridColumns());

        AttachedToVisualTree += SongSelectView_AttachedToVisualTree;
        DetachedFromVisualTree += SongSelectView_DetachedFromVisualTree;
    }

    private void UpdateGridColumns()
    {
        if (Bounds.Width <= 0) return;

        var targetWidth = 230;
        ColumnCount = Math.Max(1, (int)(Bounds.Width / targetWidth));
    }

    private bool IsPartOfSearchBox(Visual visual)
    {
        if (_searchBox == null) return false;

        // Check if the visual is the search box or one of its visual ancestors
        while (visual != null)
        {
            if (visual == _searchBox)
                return true;
            visual = visual.GetVisualParent();
        }
        return false;
    }

    private void SongSelectView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel != null)
        {
            // Existing keyboard handler
            _keyDownHandler = Observable.FromEventPattern<KeyEventArgs>(
                h => topLevel.KeyDown += h,
                h => topLevel.KeyDown -= h
            )
            .Subscribe(x =>
            {
                if (x.EventArgs.Key == Key.F && x.EventArgs.KeyModifiers == KeyModifiers.Control)
                {
                    if (this.FindControl<TextBox>(SearchBoxName) is TextBox searchBox)
                    {
                        searchBox.Focus();
                        searchBox.SelectAll();
                    }
                }
            });

            // Add pointer pressed handler
            _searchBox = this.FindControl<TextBox>(SearchBoxName);
            _pointerPressedHandler = Observable.FromEventPattern<PointerPressedEventArgs>(
                h => topLevel.PointerPressed += h,
                h => topLevel.PointerPressed -= h
            )
            .Subscribe(x =>
            {
                if (_searchBox != null)
                {
                    var clickedElement = x.EventArgs.Source as Visual;
                    if (clickedElement != null && !IsPartOfSearchBox(clickedElement))
                    {
                        topLevel.FocusManager?.ClearFocus();
                    }
                }
            });
        }
    }

    private void SongSelectView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _keyDownHandler?.Dispose();
        _pointerPressedHandler?.Dispose();
        _searchBox = null;
    }
}