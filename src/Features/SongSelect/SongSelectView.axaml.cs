using System.Diagnostics;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.ReactiveUI;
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

    private int _columnCount = 4;
    public int ColumnCount
    {
        get => _columnCount;
        private set
        {
            if (value != _columnCount)
                Debug.WriteLine($"[SongSelect] ColumnCount: {_columnCount} -> {value}");
            SetAndRaise(ColumnCountProperty, ref _columnCount, value);
        }
    }

    public SongSelectView()
    {
        InitializeComponent();

        AttachedToVisualTree += SongSelectView_AttachedToVisualTree;
        DetachedFromVisualTree += SongSelectView_DetachedFromVisualTree;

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
                                Focus();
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

    protected override Size MeasureOverride(Size availableSize)
    {
        Debug.WriteLine($"[SongSelect] MeasureOverride: availableSize={availableSize.Width:F1}x{availableSize.Height:F1}, ColumnCount={_columnCount}");
        if (availableSize.Width > 0 && !double.IsInfinity(availableSize.Width))
        {
            const int targetWidth = 230;
            ColumnCount = Math.Max(1, (int)(availableSize.Width / targetWidth));
        }
        var result = base.MeasureOverride(availableSize);
        Debug.WriteLine($"[SongSelect] MeasureOverride done: desired={result.Width:F1}x{result.Height:F1}");
        return result;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Debug.WriteLine($"[SongSelect] ArrangeOverride: finalSize={finalSize.Width:F1}x{finalSize.Height:F1}, ColumnCount={_columnCount}");
        if (finalSize.Width > 0)
        {
            const int targetWidth = 230;
            ColumnCount = Math.Max(1, (int)(finalSize.Width / targetWidth));
        }
        var result = base.ArrangeOverride(finalSize);
        Debug.WriteLine($"[SongSelect] ArrangeOverride done: result={result.Width:F1}x{result.Height:F1}");
        return result;
    }

    private static bool IsPartOfSearchBox(Visual visual, TextBox? searchBox)
    {
        if (searchBox == null)
            return false;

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
        if (topLevel == null)
            return;

        var searchTextBox = this.FindControl<TextBox>(SearchBoxName);
        if (searchTextBox == null)
            throw new Exception("Cannot find textbox in code behind");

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
                    x.EventArgs.Handled = true;
                }
            });
    }

    private void SongSelectView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _pointerPressedHandler?.Dispose();
    }
}
