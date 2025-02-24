using Avalonia.Interactivity;
using SongLibrary.ViewModels;

namespace SongLibrary.Views;

public partial class TestView : UserControl
{
    public TestView()
    {
        InitializeComponent();
        this.Initialized += TestView_Initialized;
    }

    private void TestView_Initialized(object? sender, EventArgs e) // Changed EventArgs here
    {
        // Get reference to WebView and pass it to ViewModel
        if (DataContext is TestViewModel vm)
        {
            vm.Initialize(this.webView);
            // vm.LoadContent();
        }
    }
}