using Avalonia.ReactiveUI;

namespace Rehearse.Features.SongSelect.Components.AddSongModal;

public partial class AddSongModalView : ReactiveUserControl<AddSongModalViewModel>
{
    public static readonly string TitleTextBoxName = "TitleTextBox";

    public AddSongModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += AddSongModalView_AttachedToVisualTree;
    }

    private async void AddSongModalView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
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