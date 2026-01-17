using Avalonia.ReactiveUI;

namespace Rehearse.Features.Shared.Modals.TextEdit;

public partial class TextEditModalView : ReactiveUserControl<TextEditModalViewModel>
{
    public static readonly string TextBoxName = "TextBox";

    public TextEditModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += EditSongModalView_AttachedToVisualTree;
    }

    private async void EditSongModalView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // Small delay to ensure modal has been rendered
        await Task.Delay(50);

        // Find and focus the title TextBox
        if (this.FindControl<TextBox>(TextBoxName) is TextBox textBox)
        {
            textBox.Focus();
            textBox.SelectAll();
        }
    }
}