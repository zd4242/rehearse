using System.Windows.Input;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using WebViewControl;

namespace SongLibrary.ViewModels;

public class TestViewModel : ViewModelBase
{
    private string _videoId;
    private WebView _webView;

    [Reactive] public string Address { get; set; }
    [Reactive] public double CurrentTime { get; set; }
    [Reactive] public double Duration { get; set; }

    public TestViewModel()
    {
        // Initialize commands
        PlayCommand = ReactiveCommand.Create(PlayVideo);
        PauseCommand = ReactiveCommand.Create(PauseVideo);
        StopCommand = ReactiveCommand.Create(StopVideo);
        SeekCommand = ReactiveCommand.Create<double>(SeekTo);

        _videoId = "QEJpZjg8GuA";
    }

    public void Initialize(WebView webView)
    {
        _webView = webView;
        
        // Load an empty page first
        _webView.Address = "about:blank";
        
        // Register the bridge
        Console.WriteLine("Initializing JavaScript bridge...");
        _webView.RegisterJavascriptObject("bridge", new
        {
            notifyState = new Action<int>(state =>
            {
                Console.WriteLine($"notifyState called with state: {state}");
                HandleStateChange(state);
            }),
            notifyTime = new Action<double, double>((time, duration) =>
            {
                Console.WriteLine($"notifyTime called with time: {time}, duration: {duration}");
                CurrentTime = time;
                Duration = duration;
            }),
            notifyError = new Action<string>(error =>
            {
                Console.WriteLine($"notifyError called with: {error}");
            })
        });

        // Wait a bit for the bridge to be ready before loading content
        Task.Delay(500).ContinueWith(_ => LoadContent());
    }

    [Reactive] public string PlayerState { get; set; }

    public ICommand PlayCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand SeekCommand { get; }

    public void LoadContent()
    {
        Console.WriteLine($"Load Content - {_webView == null}");

        if (_webView == null) return;

        string htmlContent = $@"
                <!DOCTYPE html>
                <html>
                <head>
                    <style>
                        body {{ margin: 0; overflow: hidden; }}
                        #player {{ width: 100%; height: 100vh; }}
                    </style>
                </head>
                <body>
                    <div id='player'></div>
                    <script>
                        // Wait for bridge to be available
                        function waitForBridge(callback) {{
                            if (typeof bridge !== 'undefined') {{
                                console.log('Bridge found immediately');
                                callback();
                            }} else {{
                                console.log('Waiting for bridge...');
                                setTimeout(function() {{
                                    waitForBridge(callback);
                                }}, 100);
                            }}
                        }}

                        // Initialize YouTube player only after bridge is available
                        waitForBridge(function() {{
                            var tag = document.createElement('script');
                            tag.src = 'https://www.youtube.com/iframe_api';
                            var firstScriptTag = document.getElementsByTagName('script')[0];
                            firstScriptTag.parentNode.insertBefore(tag, firstScriptTag);
                        }});

                        var player;
                        function onYouTubeIframeAPIReady() {{
                            console.log('YouTube API Ready');
                            player = new YT.Player('player', {{
                                height: '100%',
                                width: '100%',
                                videoId: '{_videoId}',
                                events: {{
                                    'onReady': onPlayerReady,
                                    'onStateChange': onPlayerStateChange
                                }},
                                playerVars: {{
                                    'controls': 1,
                                    'rel': 0
                                }}
                            }});
                        }}

                        function onPlayerReady(event) {{
                            console.log('Player is ready');
                            updatePlayerInfo();
                        }}

                        function onPlayerStateChange(event) {{
                            if (typeof bridge === 'undefined') {{
                                console.error('Bridge not available in state change');
                                return;
                            }}
                            console.log('Player state changed:', event.data);
                            bridge.notifyState(event.data);
                            updatePlayerInfo();
                        }}

                        function updatePlayerInfo() {{
                            if (typeof bridge === 'undefined') {{
                                console.error('Bridge not available in updatePlayerInfo');
                                return;
                            }}
                            if (player && player.getCurrentTime) {{
                                let currentTime = player.getCurrentTime();
                                let duration = player.getDuration();
                                console.log('Updating player info:', currentTime, duration);
                                bridge.notifyTime(currentTime, duration);
                            }}
                        }}

                        // Update time every second when playing
                        setInterval(function() {{
                            if (typeof bridge !== 'undefined') {{
                                updatePlayerInfo();
                            }}
                        }}, 1000);

                        function playVideo() {{
                            player.playVideo();
                        }}

                        function pauseVideo() {{
                            player.pauseVideo();
                        }}

                        function stopVideo() {{
                            player.stopVideo();
                        }}

                        function seekTo(seconds) {{
                            player.seekTo(seconds, true);
                        }}

                        window.onerror = function(msg, url, line) {{
                            if (typeof bridge !== 'undefined') {{
                                bridge.notifyError(msg + ' at line ' + line);
                            }}
                            console.error('Error:', msg, 'at line:', line);
                            return false;
                        }};
                    </script>
                </body>
                </html>";
        try
        {
            _webView.LoadHtml(htmlContent);
            _webView.ShowDeveloperTools();
            Console.WriteLine("Content loaded successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading content: {ex}");
        }
    }

    private void PlayVideo() => ExecutePlayerCommand("playVideo()");
    private void PauseVideo() => ExecutePlayerCommand("pauseVideo()");
    private void StopVideo() => ExecutePlayerCommand("stopVideo()");
    private void SeekTo(double seconds) => ExecutePlayerCommand($"seekTo({seconds})");

    private void ExecutePlayerCommand(string command)
    {
        try
        {
            _webView?.ExecuteScript(command);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error executing command {command}: {ex.Message}");
        }
    }

    public void HandleStateChange(int state)
    {
        PlayerState = state switch
        {
            -1 => "Unstarted",
            0 => "Ended",
            1 => "Playing",
            2 => "Paused",
            3 => "Buffering",
            5 => "Video Cued",
            _ => "Unknown"
        };
    }
}

