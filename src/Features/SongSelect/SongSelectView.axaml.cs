using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia.Input;
using Avalonia.ReactiveUI;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI;

namespace Rehearse.Features.SongSelect;

public partial class SongSelectView : ReactiveUserControl<SongSelectViewModel>
{
    public static readonly string SearchBoxName = "SearchBox";
    public static readonly string FilterMenuButtonName = "FilterMenuButton";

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

        // List to viewmodel for hotkey actions
        this.WhenActivated(disposables =>
        {
            if (ViewModel == null) return;

            ViewModel.ViewInteraction
                .Subscribe(action =>
                {
                    switch (action)
                    {
                        case SongSelectViewActions.FocusSearch:
                            var box = this.FindControl<TextBox>(SearchBoxName);
                            box?.Focus();
                            box?.SelectAll();
                            break;

                        case SongSelectViewActions.ClearAndUnfocusSearch:
                            var searchBox = this.FindControl<TextBox>(SearchBoxName);
                            if (searchBox != null && searchBox.IsFocused)
                            {
                                searchBox.Clear();
                                Focus(); // Unfocus the textbox
                            }
                            break;

                        case SongSelectViewActions.CloseFilterMenuFlyout:
                            this.FindControl<Button>(FilterMenuButtonName)?.Flyout?.Hide();
                            break;

                    }
                })
                .DisposeWith(disposables);
        });
    }

    private void UpdateGridColumns()
    {
        if (Bounds.Width <= 0)
            return;

        const int targetWidth = 230;
        ColumnCount = Math.Max(1, (int)(Bounds.Width / targetWidth));
    }

    private static bool IsPartOfSearchBox(Visual visual, TextBox? searchBox)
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
        Dispatcher.UIThread.Post(UpdateGridColumns, DispatcherPriority.Loaded);

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null)
            return;

        var searchTextBox = this.FindControl<TextBox>(SearchBoxName);
        if (searchTextBox == null)
            throw new Exception("Cannot find textbox in code behind");

        // Add pointer pressed handler
        _pointerPressedHandler = Observable.FromEventPattern<PointerPressedEventArgs>(
                h => topLevel.PointerPressed += h,
                h => topLevel.PointerPressed -= h
            )
            .Subscribe(x =>
            {
                if (x.EventArgs.Source is not Visual clickedElement)
                    return;

                if (searchTextBox.IsFocused && !IsPartOfSearchBox(clickedElement, searchTextBox))
                {
                    Focus();
                    x.EventArgs.Handled = true; // Indicate we handled the press here
                }
            });
    }

    private void SongSelectView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _pointerPressedHandler?.Dispose();
    }
}