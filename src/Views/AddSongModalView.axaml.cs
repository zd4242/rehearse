using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using SongLibrary.ViewModels;

namespace SongLibrary.Views;

public partial class AddSongModalView : UserControl
{
    public static readonly string TitleTextBoxName = "TitleTextBox";

    public AddSongModalView()
    {
        InitializeComponent();
        AttachedToVisualTree += AddSongModalView_AttachedToVisualTree;

        // Handle keyboard shortcuts
        KeyDown += (s, e) =>
        {
            // CTRL + V
            if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control)
            {
                if (DataContext is AddSongModalViewModel vm)
                {
                    vm.PasteImageCommand.Execute(null);
                }
            }
        };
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