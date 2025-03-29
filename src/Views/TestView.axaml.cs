using SongLibrary.ViewModels;

namespace SongLibrary.Views;

public partial class TestView : UserControl
{
    public TestView()
    {
        InitializeComponent();

        webView.WebViewInitialized += () =>
        {
            if (DataContext is TestViewModel vm)
            {
                vm.Initialize(this.webView);
                // vm.LoadContent();
            }
        };
    }
}