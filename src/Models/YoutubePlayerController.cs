namespace SongLibrary.Models;

public class YouTubePlayerController
{
    // private readonly WebView _webView;

    // public YouTubePlayerController(WebView webView)
    // {
    //     _webView = webView;
    // }

    // public void SetAddress(string address)
    // {
    //     _webView.Address = address;
    // }

    // private void ExecuteJavaScript(string script)
    // {
    //     _webView.ExecuteScript(script);
    // }

    // public async Task PauseAndUnmuteAsync()
    // {
    //     // Wait a bit to ensure the video has started
    //     await Task.Delay(1000);

    //     // Attempt to pause and unmute the video
    //     ExecuteJavaScript(@"
    //         function attemptPauseAndUnmute() {
    //             var video = document.querySelector('video');
    //             if (video) {
    //                 video.volume = 1;
    //                 video.muted = false;
    //                 setTimeout(() => {
    //                     video.pause();
    //                     console.log('Video unmuted and paused');
    //                 }, 100);
    //                 return true;
    //             }
    //             return false;
    //         }

    //         // Try to pause and unmute immediately
    //         if (!attemptPauseAndUnmute()) {
    //             // If it fails, retry a few times
    //             var attempts = 0;
    //             var intervalId = setInterval(function() {
    //                 if (attemptPauseAndUnmute() || attempts >= 5) {
    //                     clearInterval(intervalId);
    //                 }
    //                 attempts++;
    //             }, 500);
    //         }
    //     ");
    // }

    // public void PlayPauseVideo()
    // {
    //     ExecuteJavaScript(@"
    //         var video = document.querySelector('video');
    //         if (video) {
    //             if (video.paused) {
    //                 video.play();
    //             } else {
    //                 video.pause();
    //             }
    //         }
    //     ");
    // }

    // public void SeekVideo(int seconds)
    // {
    //     ExecuteJavaScript($@"
    //         var video = document.querySelector('video');
    //         if (video) {{
    //             video.currentTime += {seconds};
    //         }}
    //     ");
    // }

    // public void SetVolume(int volume)
    // {
    //     ExecuteJavaScript($@"
    //         var video = document.querySelector('video');
    //         if (video) {{
    //             video.volume = {volume / 100.0};
    //             video.muted = false;  // Unmute when setting volume
    //         }}
    //     ");
    // }

    // public void Mute()
    // {
    //     ExecuteJavaScript(@"
    //         var video = document.querySelector('video');
    //         if (video) {
    //             video.muted = true;
    //         }
    //     ");
    // }

    // public void Unmute()
    // {
    //     ExecuteJavaScript(@"
    //         var video = document.querySelector('video');
    //         if (video) {
    //             video.muted = false;
    //         }
    //     ");
    // }
}