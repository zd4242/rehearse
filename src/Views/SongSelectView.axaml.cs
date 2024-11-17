using System.Reactive.Linq;
using Avalonia.Input;

namespace SongLibrary.Views;

public partial class SongSelectView : UserControl
{
    private const string SearchBoxName = "SearchBox";
    private IDisposable? _keyDownHandler;

    public SongSelectView()
    {
        InitializeComponent();

        AttachedToVisualTree += SongSelectView_AttachedToVisualTree;
        DetachedFromVisualTree += SongSelectView_DetachedFromVisualTree;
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