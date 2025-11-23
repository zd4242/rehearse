using Avalonia.ReactiveUI;

namespace Rehearse.Features.Shared.Modals.EditSong;

public partial class EditSongModalView : ReactiveUserControl<EditSongModalViewModel>
{
    public static readonly string TitleTextBoxName = "TitleTextBox";

    public EditSongModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += EditSongModalView_AttachedToVisualTree;
    }

    private async void EditSongModalView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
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