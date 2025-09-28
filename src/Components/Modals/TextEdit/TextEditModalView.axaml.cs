namespace SongLibrary.Features.Components.Modals.TextEdit;

public partial class TextEditModalView : UserControl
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
        }
    }
}