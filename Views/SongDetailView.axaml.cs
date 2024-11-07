using Avalonia.Controls;
using Avalonia.Input;
using SongLibrary.ViewModels;

namespace SongLibrary.Views;

public partial class SongDetailView : UserControl
{
    public SongDetailView()
    {
        InitializeComponent();

        // Add pointer pressed event handler
        PointerPressed += SongDetailView_PointerPressed;
    }

    private void SongDetailView_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Check if the pointer event was from a mouse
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

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        // Clean up event handler when the control is detached
        PointerPressed -= SongDetailView_PointerPressed;
        base.OnDetachedFromVisualTree(e);
    }
}