using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

namespace SongLibrary.Views;

public partial class AddSongModalView : UserControl
{
    public static readonly string TitleTextBoxName = "TitleTextBox";
  
    public AddSongModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += AddSongModalView_AttachedToVisualTree;
    }

    private async void AddSongModalView_AttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // Small delay to ensure modal is rendered
        await Task.Delay(50);

        // Find and focus the title TextBox
        if (this.FindControl<TextBox>(TitleTextBoxName) is TextBox titleTextBox)
        {
            titleTextBox.Focus();
        }
    }
}