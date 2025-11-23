using System.Reactive.Linq;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Rehearse.Features.SongSelect;

public partial class SongSelectView : UserControl
{
    public static readonly string SearchBoxName = "SearchBox";

    private IDisposable? _keyDownHandler;
    private IDisposable? _pointerPressedHandler;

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
        if (Bounds.Width <= 0)
            return;

        var targetWidth = 230;
        ColumnCount = Math.Max(1, (int)(Bounds.Width / targetWidth));
    }

    private static bool IsPartOfSearchBox(Visual visual, TextBox searchBox)
    {
        if (searchBox == null)
            return false;

        // Check if the visual is the search box or one of its visual ancestors
        var currentVisual = visual;
        while (currentVisual != null)
        {
            if (currentVisual == searchBox)
                return true;

            currentVisual = currentVisual.GetVisualParent();
        }

        return false;
    }

    private void SongSelectView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        Focus();

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel != null)
        {
            var searchTextBox = this.FindControl<TextBox>(SearchBoxName);
            if (searchTextBox == null)
                throw new Exception("Cannot find textbox in codebehind");

            // Existing keyboard handler
            _keyDownHandler = Observable.FromEventPattern<KeyEventArgs>(
                h => topLevel.KeyDown += h,
                h => topLevel.KeyDown -= h
            )
            .Subscribe(x =>
            {
                // Focus search textbox on Ctrl + F
                if (x.EventArgs.Key == Key.F
                    && x.EventArgs.KeyModifiers == KeyModifiers.Control
                    && searchTextBox != null)
                {
                    searchTextBox.Focus(); // TODO: Fix this stealing focus from the modal when active. Check if currently focused element is a part (child) of this user control
                    searchTextBox.SelectAll();
                    x.EventArgs.Handled = true; // Prevent further processing
                }

                // Clear and unfocus textbox with ESC
                else if (x.EventArgs.Key == Key.Escape
                    && searchTextBox != null
                    && searchTextBox.IsFocused)
                {
                    searchTextBox.Clear();
                    Focus();
                    x.EventArgs.Handled = true; // Prevent further processing
                }
            });

            // Add pointer pressed handler
            _pointerPressedHandler = Observable.FromEventPattern<PointerPressedEventArgs>(
                h => topLevel.PointerPressed += h,
                h => topLevel.PointerPressed -= h
            )
            .Subscribe(x =>
            {
                var clickedElement = x.EventArgs.Source as Visual;
                if (clickedElement == null)
                    return;

                if (searchTextBox.IsFocused && !IsPartOfSearchBox(clickedElement, searchTextBox))
                {
                    Focus();
                    x.EventArgs.Handled = true; // Indicate we handled the press here
                }

                // else if (!searchTextBox.IsFocused && this.IsVisualAncestorOf(clickedElement))
                // {
                //     Focus();
                // }
            });
        }
    }

    private void SongSelectView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _keyDownHandler?.Dispose();
        _pointerPressedHandler?.Dispose();
    }
}