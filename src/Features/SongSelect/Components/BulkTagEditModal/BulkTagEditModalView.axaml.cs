using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongSelect.Components.BulkTagEditModal;

public partial class BulkTagEditModalView : ReactiveUserControl<BulkTagEditModalViewModel>
{
    public static readonly string TitleTextBoxName = "TitleTextBox";

    public BulkTagEditModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += BulkTagEditModalView_AttachedToVisualTree;
    }

    private async void BulkTagEditModalView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // Small delay to ensure modal has been rendered
        await Task.Delay(50);

        // Find and focus the title TextBox
        if (this.FindControl<TextBox>(TitleTextBoxName) is TextBox titleTextBox)
        {
            titleTextBox.Focus();
        }
    }
}