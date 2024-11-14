using Avalonia.Controls;
using WebViewControl;
using SongLibrary.ViewModels;

namespace SongLibrary.Views;

public partial class VideoPlayerView : UserControl
{
    public VideoPlayerView()
    {
        InitializeComponent();
        
        // Set up the WebView and create the ViewModel
        DataContext = new VideoPlayerViewModel(new WebView());
    }
}