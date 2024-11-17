using System.Reactive.Linq;
using Avalonia.Input;

namespace SongLibrary.Views;

public partial class SongSelectView : UserControl
{
    private const string SearchBoxName = "SearchBox";
    private IDisposable? _keyDownHandler;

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

        var targetWidth = 250;
        ColumnCount = Math.Max(1, (int)(Bounds.Width / targetWidth));
    }

    private void SongSelectView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel != null)
        {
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
        }
    }

    private void SongSelectView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _keyDownHandler?.Dispose();
    }
}