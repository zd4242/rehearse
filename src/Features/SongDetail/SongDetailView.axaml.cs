using Avalonia.Input;

namespace Rehearse.Features.SongDetail;

public partial class SongDetailView : UserControl
{
    public SongDetailView()
    {
        InitializeComponent();

        // Add pointer pressed event handler for back navigation
        PointerPressed += SongDetailView_PointerPressed;

        DetachedFromVisualTree += SongDetailView_DetachedFromVisualTree;
    }

    private void SongDetailView_DetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        PointerPressed -= SongDetailView_PointerPressed;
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