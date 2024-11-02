using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using SongLibrary.ViewModels;
using WebViewControl;

namespace SongLibrary.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // var webview = this.FindControl<WebView>("webView");
        // // if (webview == null)
        // // {
        // //     throw new System.Exception("Cannot find webView component");
        // // }

        // var songListBox = this.Find<ListBox>("songListBox");
        // // if (songListBox == null)
        // // {
        // //     throw new System.Exception("Cannot find songListBox component");
        // // }

        // DataContext = new MainWindowViewModel(webview, songListBox);
        // DataContext = new MainWindowViewModel();
    }
}