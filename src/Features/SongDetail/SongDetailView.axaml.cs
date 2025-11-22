using Avalonia.Input;
using System.Reactive.Linq;
using Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

namespace Rehearse.Features.SongDetail;

public partial class SongDetailView : UserControl
{
    private IDisposable? _keyDownHandler;

    public SongDetailView()
    {
        InitializeComponent();

        // Add pointer pressed event handler for back navigation
        PointerPressed += SongDetailView_PointerPressed;

        // TODO: uncomment
        // // Set up keyboard handling when the control is attached to the visual tree
        AttachedToVisualTree += SongDetailView_AttachedToVisualTree;
        DetachedFromVisualTree += SongDetailView_DetachedFromVisualTree;
    }

    private void SongDetailView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel != null)
        {
            // TODO: replace with other keybinds rather than global listener?

            // Handle keyboard shortcuts globally for the window
            _keyDownHandler = Observable.FromEventPattern<KeyEventArgs>(
                h => topLevel.KeyDown += h,
                h => topLevel.KeyDown -= h
            )
            .Subscribe(x =>
            {
                if (DataContext is SongDetailViewModel viewModel
                    && !viewModel.IsNotesVisible
                    && viewModel.SelectedTab?.ViewModel is TablatureDisplayViewModel tablatureDisplayVm)
                {
                    switch (x.EventArgs.Key)
                    {
                        case Key.Left:
                        case Key.Down:
                            tablatureDisplayVm.PreviousImageCommand.Execute(null);
                            break;

                        case Key.Right:
                        case Key.Up:
                            tablatureDisplayVm.NextImageCommand.Execute(null);
                            break;

                        case Key.V when x.EventArgs.KeyModifiers == KeyModifiers.Control:
                            tablatureDisplayVm.HandleImagePasteCommand.Execute(null);
                            break;
                    }
                }
            });
        }
    }

    private void SongDetailView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        PointerPressed -= SongDetailView_PointerPressed;
        _keyDownHandler?.Dispose();
        base.OnDetachedFromVisualTree(e);
    }

    private void SongDetailView_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsXButton1Pressed)
        {
            if (DataContext is SongDetailViewModel viewModel)
            {
                viewModel.NavigateBackCommand.Execute(null);
            }
            e.Handled = true;
        }
    }
}