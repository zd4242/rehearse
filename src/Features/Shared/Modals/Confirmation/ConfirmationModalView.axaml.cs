using Avalonia.ReactiveUI;

namespace Rehearse.Features.Shared.Modals.Confirmation;

public partial class ConfirmationModalView : ReactiveUserControl<ConfirmationModalViewModel>
{
    public static readonly string ConfirmButtonName = "ConfirmButton";

    public ConfirmationModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += EditSongModalView_AttachedToVisualTree;
    }

    private async void EditSongModalView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // Small delay to ensure modal has been rendered
        await Task.Delay(50);

        // Find and focus the title TextBox
        if (this.FindControl<Button>(ConfirmButtonName) is Button btn)
        {
            btn.Focus();
        }
    }
}